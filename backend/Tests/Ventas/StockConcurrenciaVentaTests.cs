using API.Data;
using API.DTO.Request.Ventas;
using API.Models;
using API.Services.Auditoria;
using API.Services.Caja;
using API.Services.Common;
using API.Services.Ventas;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace API.Tests.Ventas;

/// <summary>
/// Stock deductions during a sale must be atomic at the database level:
/// two concurrent sales of the last unit cannot both succeed, and repeated
/// product lines are aggregated before validating and deducting.
/// </summary>
public class StockConcurrenciaVentaTests
{
    private const int NegocioId = 1;
    private const int UsuarioId = 1;
    private const int ClienteConsumidorFinalId = 1;

    private sealed class TestCurrentUser : ICurrentUserService
    {
        public int UserId => StockConcurrenciaVentaTests.UsuarioId;
        public int NegocioId => StockConcurrenciaVentaTests.NegocioId;
        public string Rol => "Dueño";
        public bool IsAdmin => true;
    }

    private static string CreateConnectionString(string dbPath)
        => $"Data Source={dbPath};Default Timeout=30;Pooling=False";

    private static async Task<string> CreateSeededDatabaseAsync(int stockInicial)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"rokey-stock-{Guid.NewGuid():N}.db");
        await using var connection = new SqliteConnection(CreateConnectionString(dbPath));
        await connection.OpenAsync();

        await using var context = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();

        context.Negocios.Add(new Negocio
        {
            Id = NegocioId,
            Nombre = "Cerrajería Don José",
            CUIT = "20-12345678-9",
            Direccion = "Av. Siempre Viva 123",
            Estado = Enums.EstadoNegocio.Activo,
            Tipo = Enums.TipoNegocio.Cerrajeria,
            FechaInicioActividades = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        });
        context.Usuarios.Add(new Usuario
        {
            Id = UsuarioId,
            Id_negocio = NegocioId,
            Nombre = "Ana",
            Apellido = "Pérez",
            Email = "ana@test.com",
            PasswordHash = "hash",
            Rol = Enums.RolUsuario.Dueño
        });
        context.Clientes.Add(new Cliente
        {
            Id = ClienteConsumidorFinalId,
            Id_negocio = NegocioId,
            Nombre = "Consumidor Final",
            FechaAlta = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Activo = true
        });
        context.Productos.Add(new Producto
        {
            Id = 1,
            Id_negocio = NegocioId,
            IdUsuarioCreador = UsuarioId,
            Nombre = "Cerradura",
            PrecioCompra = 50m,
            PrecioVenta = 100m,
            StockActual = stockInicial,
            StockMinimo = 1,
            EsServicio = false,
            Activo = true
        });
        context.Cajas.Add(new API.Models.Caja
        {
            Id = 1,
            Id_negocio = NegocioId,
            Id_usuario_apertura = UsuarioId,
            FechaApertura = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc),
            MontoInicial = 0m,
            Estado = "Abierta"
        });

        await context.SaveChangesAsync();
        return dbPath;
    }

    private static AppDbContext CreateContext(SqliteConnection connection)
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);

    private static Mock<IAuditoriaService> CreateAuditoriaMock()
    {
        var auditoria = new Mock<IAuditoriaService>();
        auditoria.Setup(a => a.RegistrarAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<object?>(),
                It.IsAny<object?>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return auditoria;
    }

    private static CrearVentaRequest CreateRequest(params DetalleVentaRequest[] detalles)
    {
        var request = new CrearVentaRequest
        {
            IdCliente = ClienteConsumidorFinalId,
            Detalles = detalles.ToList(),
            Pagos = new List<PagoRequest>
            {
                new()
                {
                    MetodoPago = Enums.MetodoPago.Efectivo,
                    Monto = detalles.Sum(d => d.Cantidad * d.PrecioUnitario)
                }
            }
        };
        return request;
    }

    /// <summary>
    /// Runs one sale on its own SQLite connection/context. Returns null on success
    /// or the thrown exception.
    /// </summary>
    private static async Task<Exception?> AttemptSaleAsync(string dbPath, CrearVentaRequest request)
    {
        await using var connection = new SqliteConnection(CreateConnectionString(dbPath));
        await connection.OpenAsync();
        await using var context = CreateContext(connection);

        var currentUser = new TestCurrentUser();
        var auditoria = CreateAuditoriaMock();
        var cajaService = new CajaService(context, currentUser, auditoria.Object);
        var service = new VentaService(
            context,
            currentUser,
            cajaService,
            auditoria.Object,
            NullLogger<VentaService>.Instance);

        try
        {
            await service.CrearVentaAsync(request, CancellationToken.None);
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    [Fact]
    public async Task CrearVentaAsync_DosVentasSimultaneasDeLaUltimaUnidad_UnaSeRechazaYElStockQuedaEnCero()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 1);
        try
        {
            // Hold the SQLite write lock so both sales pass the in-memory stock check
            // (both read stock = 1) and then contend on the first write inside their transaction.
            await using var guard = new SqliteConnection(CreateConnectionString(dbPath));
            await guard.OpenAsync();
            await using (var begin = guard.CreateCommand())
            {
                begin.CommandText = "BEGIN IMMEDIATE;";
                await begin.ExecuteNonQueryAsync();
            }

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = Task.Run(async () =>
            {
                await gate.Task;
                return await AttemptSaleAsync(dbPath, CreateRequest(new DetalleVentaRequest
                {
                    IdProducto = 1,
                    Cantidad = 1,
                    PrecioUnitario = 100m
                }));
            });
            var second = Task.Run(async () =>
            {
                await gate.Task;
                return await AttemptSaleAsync(dbPath, CreateRequest(new DetalleVentaRequest
                {
                    IdProducto = 1,
                    Cantidad = 1,
                    PrecioUnitario = 100m
                }));
            });

            gate.SetResult();
            await Task.Delay(600);

            await using (var release = guard.CreateCommand())
            {
                release.CommandText = "ROLLBACK;";
                await release.ExecuteNonQueryAsync();
            }

            var outcomes = await Task.WhenAll(first, second);

            var failures = outcomes.Where(e => e is not null).ToList();
            Assert.Single(failures);
            var failure = Assert.IsType<InvalidOperationException>(failures[0]);
            Assert.StartsWith("Stock insuficiente para el producto: Cerradura.", failure.Message);

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            Assert.Equal(0, (await verify.Productos.SingleAsync()).StockActual);
            Assert.Equal(1, await verify.Ventas.CountAsync());
            Assert.Equal(1, await verify.DetallesVenta.CountAsync());
            Assert.Equal(1, await verify.Pagos.CountAsync());

            var movimientoStock = await verify.MovimientosStock.SingleAsync();
            Assert.Equal(Enums.TipoMovimiento.VentaSalida, movimientoStock.TipoMovimiento);
            Assert.Equal(1, movimientoStock.Cantidad);
            Assert.Equal(1, movimientoStock.StockAnterior);
            Assert.Equal(0, movimientoStock.StockNuevo);

            var movimientoCaja = await verify.MovimientosCaja.SingleAsync();
            Assert.Equal("Ingreso", movimientoCaja.Tipo);
            Assert.Equal(100m, movimientoCaja.Monto);
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    [Fact]
    public async Task CrearVentaAsync_MismoProductoEnVariasLineasQueSuperaElStock_SeRechazaSinMutarNada()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 1);
        try
        {
            var request = CreateRequest(
                new DetalleVentaRequest { IdProducto = 1, Cantidad = 1, PrecioUnitario = 100m },
                new DetalleVentaRequest { IdProducto = 1, Cantidad = 1, PrecioUnitario = 100m });

            var exception = await AttemptSaleAsync(dbPath, request);

            var failure = Assert.IsType<InvalidOperationException>(exception);
            Assert.StartsWith("Stock insuficiente para el producto: Cerradura.", failure.Message);

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            Assert.Equal(1, (await verify.Productos.SingleAsync()).StockActual);
            Assert.Equal(0, await verify.Ventas.CountAsync());
            Assert.Equal(0, await verify.DetallesVenta.CountAsync());
            Assert.Equal(0, await verify.MovimientosStock.CountAsync());
            Assert.Equal(0, await verify.MovimientosCaja.CountAsync());
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    [Fact]
    public async Task CrearVentaAsync_MismoProductoEnVariasLineasDentroDelStock_DescuentaUnaSolaVezAgregada()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 3);
        try
        {
            var request = CreateRequest(
                new DetalleVentaRequest { IdProducto = 1, Cantidad = 1, PrecioUnitario = 100m },
                new DetalleVentaRequest { IdProducto = 1, Cantidad = 1, PrecioUnitario = 120m });

            var exception = await AttemptSaleAsync(dbPath, request);
            Assert.Null(exception);

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            Assert.Equal(1, (await verify.Productos.SingleAsync()).StockActual);
            Assert.Equal(1, await verify.Ventas.CountAsync());
            Assert.Equal(2, await verify.DetallesVenta.CountAsync());

            var movimientoStock = await verify.MovimientosStock.SingleAsync();
            Assert.Equal(2, movimientoStock.Cantidad);
            Assert.Equal(3, movimientoStock.StockAnterior);
            Assert.Equal(1, movimientoStock.StockNuevo);
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    [Fact]
    public async Task AnularVentaAsync_MismoProductoEnVariasLineas_SumaElStockAgregadoEnUnSoloMovimiento()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 4);
        try
        {
            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var seed = CreateContext(connection);
                await SeedVentaAsync(seed, 1, (1, 1, 100m), (1, 2, 100m));
            }

            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var context = CreateContext(connection);
                var currentUser = new TestCurrentUser();
                var auditoria = CreateAuditoriaMock();
                var cajaService = new CajaService(context, currentUser, auditoria.Object);
                var service = new VentaService(
                    context,
                    currentUser,
                    cajaService,
                    auditoria.Object,
                    NullLogger<VentaService>.Instance);

                await service.AnularVentaAsync(
                    1,
                    new AnularVentaRequest { Motivo = "Error" },
                    CancellationToken.None);
            }

            Assert.Equal(7, (await GetProductoAsync(dbPath)).StockActual);

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            Assert.True((await verify.Ventas.SingleAsync()).Anulada);
            var movimiento = await verify.MovimientosStock.SingleAsync();
            Assert.Equal(Enums.TipoMovimiento.VentaAnulacion, movimiento.TipoMovimiento);
            Assert.Equal(3, movimiento.Cantidad);
            Assert.Equal(4, movimiento.StockAnterior);
            Assert.Equal(7, movimiento.StockNuevo);
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    [Fact]
    public async Task Producto_CheckConstraint_RechazaStockNegativoEnBaseDeDatos()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 1);
        try
        {
            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                var exception = await Assert.ThrowsAsync<SqliteException>(async () =>
                {
                    await using var cmd = connection.CreateCommand();
                    cmd.CommandText = "UPDATE producto SET \"StockActual\" = -1 WHERE \"Id\" = 1";
                    await cmd.ExecuteNonQueryAsync();
                });
                Assert.Contains("CHECK constraint failed", exception.Message, StringComparison.OrdinalIgnoreCase);
            }

            Assert.Equal(1, (await GetProductoAsync(dbPath)).StockActual);
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    private static async Task SeedVentaAsync(
        AppDbContext context,
        int id,
        params (int Producto, int Cantidad, decimal Precio)[] lineas)
    {
        context.Ventas.Add(new Venta
        {
            Id = id,
            Id_negocio = NegocioId,
            IdUsuario = UsuarioId,
            IdCliente = ClienteConsumidorFinalId,
            FechaVenta = new DateTime(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc),
            TotalVenta = lineas.Sum(l => l.Cantidad * l.Precio),
            Anulada = false
        });
        foreach (var (producto, cantidad, precio) in lineas)
        {
            context.DetallesVenta.Add(new DetalleVenta
            {
                IdVenta = id,
                IdProducto = producto,
                Cantidad = cantidad,
                PrecioUnitario = precio
            });
        }
        await context.SaveChangesAsync();
    }

    private static async Task<Producto> GetProductoAsync(string dbPath)
    {
        await using var connection = new SqliteConnection(CreateConnectionString(dbPath));
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
        return await context.Productos.AsNoTracking().SingleAsync();
    }

    private static void TryDelete(string dbPath)
    {
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm", "-journal" })
        {
            try
            {
                if (File.Exists(dbPath + suffix))
                    File.Delete(dbPath + suffix);
            }
            catch
            {
                // Best-effort cleanup of the temp database.
            }
        }
    }
}
