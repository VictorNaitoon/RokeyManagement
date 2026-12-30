using API.Data;
using API.DTO.Request.Compras;
using API.DTO.Request.Productos;
using API.DTO.Response.Caja;
using API.Exceptions;
using API.Models;
using API.Services.Auditoria;
using API.Services.Caja;
using API.Services.Common;
using API.Services.Compras;
using API.Services.Presupuestos;
using API.Services.Productos;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace API.Tests.Stock;

/// <summary>
/// Every stock-modifying route uses atomic relative updates (conditional when subtracting),
/// aggregates per product and records one MovimientoStock per product with real values.
/// </summary>
public class StockAtomicoRutasTests
{
    private const int NegocioId = 1;
    private const int UsuarioId = 1;
    private const int ClienteId = 1;
    private const int ProveedorId = 1;

    private sealed class TestCurrentUser : ICurrentUserService
    {
        public int UserId => StockAtomicoRutasTests.UsuarioId;
        public int NegocioId => StockAtomicoRutasTests.NegocioId;
        public string Rol => "Dueño";
    }

    private static string CreateConnectionString(string dbPath)
        => $"Data Source={dbPath};Default Timeout=30;Pooling=False";

    private static AppDbContext CreateContext(SqliteConnection connection)
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);

    private static async Task<string> CreateSeededDatabaseAsync(int stockInicial)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"rokey-stock-rutas-{Guid.NewGuid():N}.db");
        await using var connection = new SqliteConnection(CreateConnectionString(dbPath));
        await connection.OpenAsync();
        await using var context = CreateContext(connection);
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
            Id = ClienteId,
            Id_negocio = NegocioId,
            Nombre = "Consumidor Final",
            FechaAlta = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Activo = true
        });
        context.Proveedores.Add(new Proveedor
        {
            Id = ProveedorId,
            Id_negocio = NegocioId,
            Nombre = "Distribuidora Central",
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

    private static Mock<ICajaService> CreateCajaMock()
    {
        var caja = new Mock<ICajaService>();
        caja.Setup(c => c.AgregarMovimientoAsync(
                It.IsAny<API.DTO.Request.Caja.AgregarMovimientoCajaRequest>(),
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MovimientoCajaResponse());
        return caja;
    }

    private static async Task SeedPresupuestoAsync(
        AppDbContext context,
        int id,
        params (int Producto, int Cantidad, decimal Precio)[] lineas)
    {
        context.Presupuestos.Add(new Presupuesto
        {
            Id = id,
            Id_negocio = NegocioId,
            IdUsuario = UsuarioId,
            IdCliente = ClienteId,
            FechaEmision = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            FechaVencimiento = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
            Estado = Enums.EstadoPresupuesto.Pendiente,
            TotalPresupuesto = lineas.Sum(l => l.Cantidad * l.Precio)
        });
        foreach (var (producto, cantidad, precio) in lineas)
        {
            context.DetallesPresupuesto.Add(new DetallePresupuesto
            {
                IdPresupuesto = id,
                IdProducto = producto,
                Cantidad = cantidad,
                PrecioPactado = precio
            });
        }
        await context.SaveChangesAsync();
    }

    private static async Task SeedCompraAsync(
        AppDbContext context,
        int id,
        params (int Producto, int Cantidad, decimal Precio)[] lineas)
    {
        context.Compras.Add(new Compra
        {
            Id = id,
            Id_negocio = NegocioId,
            IdProveedor = ProveedorId,
            IdUsuario = UsuarioId,
            FechaCompra = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc),
            TotalGasto = lineas.Sum(l => l.Cantidad * l.Precio),
            NumeroComprobante = $"F-{id:000}",
            Anulada = false
        });
        foreach (var (producto, cantidad, precio) in lineas)
        {
            context.DetallesCompra.Add(new DetalleCompra
            {
                IdCompra = id,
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

    // ---------- PresupuestoService.ConvertirAVentaAsync ----------

    [Fact]
    public async Task ConvertirAVentaAsync_MismoProductoEnVariasLineas_DescuentaAgregadoEnUnMovimiento()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 5);
        try
        {
            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var seed = CreateContext(connection);
                await SeedPresupuestoAsync(seed, 1, (1, 1, 100m), (1, 2, 100m));
            }

            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var context = CreateContext(connection);
                var service = new PresupuestoService(
                    context,
                    new TestCurrentUser(),
                    CreateAuditoriaMock().Object,
                    NullLogger<PresupuestoService>.Instance);

                await service.ConvertirAVentaAsync(1, CancellationToken.None);
            }

            Assert.Equal(2, (await GetProductoAsync(dbPath)).StockActual);

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            Assert.Equal(Enums.EstadoPresupuesto.Aceptado, (await verify.Presupuestos.SingleAsync()).Estado);
            Assert.Equal(1, await verify.Ventas.CountAsync());
            Assert.Equal(2, await verify.DetallesVenta.CountAsync());
            var movimiento = await verify.MovimientosStock.SingleAsync();
            Assert.Equal(Enums.TipoMovimiento.VentaSalida, movimiento.TipoMovimiento);
            Assert.Equal(3, movimiento.Cantidad);
            Assert.Equal(5, movimiento.StockAnterior);
            Assert.Equal(2, movimiento.StockNuevo);
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    [Fact]
    public async Task ConvertirAVentaAsync_DosPresupuestosSimultaneosPorLaUltimaUnidad_UnoSeRechaza()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 1);
        try
        {
            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var seed = CreateContext(connection);
                await SeedPresupuestoAsync(seed, 1, (1, 1, 100m));
                await SeedPresupuestoAsync(seed, 2, (1, 1, 100m));
            }

            async Task<Exception?> ConvertirAsync(int presupuestoId)
            {
                await using var connection = new SqliteConnection(CreateConnectionString(dbPath));
                await connection.OpenAsync();
                await using var context = CreateContext(connection);
                var service = new PresupuestoService(
                    context,
                    new TestCurrentUser(),
                    CreateAuditoriaMock().Object,
                    NullLogger<PresupuestoService>.Instance);
                try
                {
                    await service.ConvertirAVentaAsync(presupuestoId, CancellationToken.None);
                    return null;
                }
                catch (Exception ex)
                {
                    return ex;
                }
            }

            await using var guard = new SqliteConnection(CreateConnectionString(dbPath));
            await guard.OpenAsync();
            await using (var begin = guard.CreateCommand())
            {
                begin.CommandText = "BEGIN IMMEDIATE;";
                await begin.ExecuteNonQueryAsync();
            }

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = Task.Run(async () => { await gate.Task; return await ConvertirAsync(1); });
            var second = Task.Run(async () => { await gate.Task; return await ConvertirAsync(2); });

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

            Assert.Equal(0, (await GetProductoAsync(dbPath)).StockActual);

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            Assert.Equal(1, await verify.Ventas.CountAsync());
            Assert.Equal(1, await verify.MovimientosStock.CountAsync());
            Assert.Equal(1, await verify.Presupuestos.CountAsync(p => p.Estado == Enums.EstadoPresupuesto.Aceptado));
            Assert.Equal(1, await verify.Presupuestos.CountAsync(p => p.Estado == Enums.EstadoPresupuesto.Pendiente));
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    // ---------- CompraService ----------

    [Fact]
    public async Task CrearCompraAsync_MismoProductoEnVariasLineas_SumaElStockAgregadoEnUnMovimiento()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 5);
        try
        {
            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var context = CreateContext(connection);
                var service = new CompraService(
                    context,
                    new TestCurrentUser(),
                    CreateCajaMock().Object,
                    CreateAuditoriaMock().Object,
                    NullLogger<CompraService>.Instance);

                await service.CreateAsync(new CrearCompraRequest
                {
                    NumeroComprobante = "F-100",
                    IdProveedor = ProveedorId,
                    Detalles = new List<DetalleCompraRequest>
                    {
                        new() { IdProducto = 1, Cantidad = 2, PrecioUnitario = 50m },
                        new() { IdProducto = 1, Cantidad = 3, PrecioUnitario = 50m }
                    }
                });
            }

            Assert.Equal(10, (await GetProductoAsync(dbPath)).StockActual);

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            Assert.Equal(1, await verify.Compras.CountAsync());
            Assert.Equal(2, await verify.DetallesCompra.CountAsync());
            var movimiento = await verify.MovimientosStock.SingleAsync();
            Assert.Equal(Enums.TipoMovimiento.CompraEntrada, movimiento.TipoMovimiento);
            Assert.Equal(5, movimiento.Cantidad);
            Assert.Equal(5, movimiento.StockAnterior);
            Assert.Equal(10, movimiento.StockNuevo);
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    [Fact]
    public async Task AnularCompraAsync_ConStockSuficiente_DescuentaAgregadoEnUnMovimiento()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 10);
        try
        {
            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var seed = CreateContext(connection);
                await SeedCompraAsync(seed, 1, (1, 1, 50m), (1, 3, 50m));
            }

            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var context = CreateContext(connection);
                var service = new CompraService(
                    context,
                    new TestCurrentUser(),
                    CreateCajaMock().Object,
                    CreateAuditoriaMock().Object,
                    NullLogger<CompraService>.Instance);

                await service.AnularAsync(1, new AnularCompraRequest { Motivo = "Error de carga" });
            }

            Assert.Equal(6, (await GetProductoAsync(dbPath)).StockActual);

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            Assert.True((await verify.Compras.SingleAsync()).Anulada);
            var movimiento = await verify.MovimientosStock.SingleAsync();
            Assert.Equal(Enums.TipoMovimiento.CompraAnulacion, movimiento.TipoMovimiento);
            Assert.Equal(-4, movimiento.Cantidad);
            Assert.Equal(10, movimiento.StockAnterior);
            Assert.Equal(6, movimiento.StockNuevo);
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    [Fact]
    public async Task AnularCompraAsync_SiElStockNoAlcanza_RechazaSinAnularNiMutarStock()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 2);
        try
        {
            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var seed = CreateContext(connection);
                await SeedCompraAsync(seed, 1, (1, 4, 50m));
            }

            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var context = CreateContext(connection);
                var service = new CompraService(
                    context,
                    new TestCurrentUser(),
                    CreateCajaMock().Object,
                    CreateAuditoriaMock().Object,
                    NullLogger<CompraService>.Instance);

                var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => service.AnularAsync(1, new AnularCompraRequest { Motivo = "Error" }));
                Assert.StartsWith("Stock insuficiente para el producto: Cerradura.", exception.Message);
            }

            Assert.Equal(2, (await GetProductoAsync(dbPath)).StockActual);

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            Assert.False((await verify.Compras.SingleAsync()).Anulada);
            Assert.Equal(0, await verify.MovimientosStock.CountAsync());
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    // ---------- ProductoService.AjustarStockAsync ----------

    [Fact]
    public async Task AjustarStockAsync_DeltaNegativoMayorAlStock_RechazaSinMutar()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 3);
        try
        {
            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var context = CreateContext(connection);
                var service = new ProductoService(
                    context,
                    new TestCurrentUser(),
                    CreateAuditoriaMock().Object,
                    NullLogger<ProductoService>.Instance);

                await Assert.ThrowsAsync<StockInsuficienteException>(
                    () => service.AjustarStockAsync(1, new AjusteStockRequest(-5, "Rotura de mercadería"), CancellationToken.None));
            }

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            var producto = await verify.Productos.AsNoTracking().SingleAsync();
            Assert.Equal(3, producto.StockActual);
            Assert.Null(producto.IdUsuarioModificador);
            Assert.Equal(0, await verify.MovimientosStock.CountAsync());
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    [Fact]
    public async Task AjustarStockAsync_DeltaValido_ActualizaStockYMarcaModificadorConUnMovimiento()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 3);
        try
        {
            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var context = CreateContext(connection);
                var service = new ProductoService(
                    context,
                    new TestCurrentUser(),
                    CreateAuditoriaMock().Object,
                    NullLogger<ProductoService>.Instance);

                var result = await service.AjustarStockAsync(1, new AjusteStockRequest(2, "Ingreso por inventario"), CancellationToken.None);
                Assert.NotNull(result);
            }

            Assert.Equal(5, (await GetProductoAsync(dbPath)).StockActual);

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            var producto = await verify.Productos.AsNoTracking().SingleAsync();
            Assert.Equal(5, producto.StockActual);
            Assert.Equal(UsuarioId, producto.IdUsuarioModificador);

            var movimiento = await verify.MovimientosStock.SingleAsync();
            Assert.Equal(Enums.TipoMovimiento.AjusteManual, movimiento.TipoMovimiento);
            Assert.Equal(2, movimiento.Cantidad);
            Assert.Equal(3, movimiento.StockAnterior);
            Assert.Equal(5, movimiento.StockNuevo);
            Assert.Equal("Ingreso por inventario", movimiento.Motivo);
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    // ---------- ProductoService.UpdateAsync (edición directa de stock por Admin) ----------

    private static ActualizarProductoRequest CreateUpdateRequest(string nombre, int stockActual) => new()
    {
        Nombre = nombre,
        CodigoBusqueda = null,
        Descripcion = "Descripción",
        PrecioVenta = 100m,
        PrecioCompra = 50m,
        StockActual = stockActual,
        StockMinimo = 1,
        EsServicio = false,
        Activo = true
    };

    [Fact]
    public async Task UpdateAsync_CambioDirectoDeStock_Admin_ActualizaYRegistraUnMovimiento()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 10);
        try
        {
            await using (var connection = new SqliteConnection(CreateConnectionString(dbPath)))
            {
                await connection.OpenAsync();
                await using var context = CreateContext(connection);
                var service = new ProductoService(
                    context,
                    new TestCurrentUser(),
                    CreateAuditoriaMock().Object,
                    NullLogger<ProductoService>.Instance);

                var result = await service.UpdateAsync(1, CreateUpdateRequest("Cerradura nueva", 7));
                Assert.NotNull(result);
            }

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            var producto = await verify.Productos.AsNoTracking().SingleAsync();
            Assert.Equal(7, producto.StockActual);
            Assert.Equal("Cerradura nueva", producto.Nombre);
            Assert.Equal(UsuarioId, producto.IdUsuarioModificador);

            var movimiento = await verify.MovimientosStock.SingleAsync();
            Assert.Equal(Enums.TipoMovimiento.AjusteManual, movimiento.TipoMovimiento);
            Assert.Equal(-3, movimiento.Cantidad);
            Assert.Equal(10, movimiento.StockAnterior);
            Assert.Equal(7, movimiento.StockNuevo);
            Assert.Equal("Edicion directa Dueno (PUT)", movimiento.Motivo);
        }
        finally
        {
            TryDelete(dbPath);
        }
    }

    [Fact]
    public async Task UpdateAsync_DosEdicionesSimultaneasDeStock_LaPerdedoraFallaYNoPisaElStock()
    {
        var dbPath = await CreateSeededDatabaseAsync(stockInicial: 10);
        try
        {
            async Task<Exception?> EditarAsync(string nombre, int stock)
            {
                await using var connection = new SqliteConnection(CreateConnectionString(dbPath));
                await connection.OpenAsync();
                await using var context = CreateContext(connection);
                var service = new ProductoService(
                    context,
                    new TestCurrentUser(),
                    CreateAuditoriaMock().Object,
                    NullLogger<ProductoService>.Instance);
                try
                {
                    await service.UpdateAsync(1, CreateUpdateRequest(nombre, stock));
                    return null;
                }
                catch (Exception ex)
                {
                    return ex;
                }
            }

            await using var guard = new SqliteConnection(CreateConnectionString(dbPath));
            await guard.OpenAsync();
            await using (var begin = guard.CreateCommand())
            {
                begin.CommandText = "BEGIN IMMEDIATE;";
                await begin.ExecuteNonQueryAsync();
            }

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = Task.Run(async () => { await gate.Task; return await EditarAsync("Edit A", 7); });
            var second = Task.Run(async () => { await gate.Task; return await EditarAsync("Edit B", 9); });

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
            var failure = Assert.IsType<DomainException>(failures[0]);
            Assert.Equal("El stock cambió mientras se editaba el producto. Recargá el producto y volvé a intentar.", failure.Message);

            await using var verifyConnection = new SqliteConnection(CreateConnectionString(dbPath));
            await verifyConnection.OpenAsync();
            await using var verify = CreateContext(verifyConnection);

            var producto = await verify.Productos.AsNoTracking().SingleAsync();
            Assert.Equal(1, await verify.MovimientosStock.CountAsync());
            var movimiento = await verify.MovimientosStock.SingleAsync();
            Assert.Equal(10, movimiento.StockAnterior);
            Assert.Equal(producto.StockActual, movimiento.StockNuevo);
            Assert.Equal(movimiento.StockNuevo == 7 ? "Edit A" : "Edit B", producto.Nombre);

            // The winner's edit and stock change belong to the same transaction.
            Assert.NotEqual(10, producto.StockActual);
        }
        finally
        {
            TryDelete(dbPath);
        }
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
