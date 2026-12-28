using API.Data;
using API.DTO.Request.Caja;
using API.DTO.Request.Ventas;
using API.DTO.Response.Caja;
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
/// A sale and its automatic cash movement must be persisted atomically:
/// either both are stored or neither is.
/// </summary>
public class VentaCajaTransaccionTests
{
    private const int NegocioId = 1;
    private const int UsuarioId = 1;

    private sealed class TestCurrentUser : ICurrentUserService
    {
        public int UserId => VentaCajaTransaccionTests.UsuarioId;
        public int NegocioId => VentaCajaTransaccionTests.NegocioId;
        public string Rol => "Dueño";
    }

    private sealed class FailingCashMovementCajaService : ICajaService
    {
        public Task<bool> TieneCajaAbiertaAsync(int negocioId, CancellationToken ct = default) => Task.FromResult(true);

        public Task<MovimientoCajaResponse> AgregarMovimientoAsync(
            AgregarMovimientoCajaRequest request,
            int userId,
            int negocioId,
            CancellationToken ct = default)
            => throw new InvalidOperationException("La caja falló al registrar el movimiento.");

        public Task<CajaResponse> AbrirCajaAsync(AperturaCajaRequest request, int userId, int negocioId, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<CajaResponse> CerrarCajaAsync(CierreCajaRequest request, int userId, int negocioId, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<EstadoCajaResponse> ObtenerEstadoCajaAsync(int negocioId, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<IEnumerable<MovimientoCajaResponse>> ObtenerMovimientosAsync(int cajaId, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<IEnumerable<MovimientoCajaResponse>> ObtenerMovimientosAsync(int cajaId, int negocioId, CancellationToken ct = default)
            => throw new NotImplementedException();
        public Task<GananciaCajaResponse> ObtenerGananciaAsync(int cajaId, int negocioId, CancellationToken ct = default)
            => throw new NotImplementedException();
    }

    private static AppDbContext CreateContext(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;
        return new AppDbContext(options);
    }

    private static async Task<(SqliteConnection Connection, AppDbContext Context)> CreateSeededContextAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var context = CreateContext(connection);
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
            Id = 1,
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
            StockActual = 10,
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
        return (connection, context);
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

    private static VentaService CreateVentaService(
        AppDbContext context,
        ICajaService cajaService,
        IAuditoriaService auditoria)
        => new VentaService(
            context,
            new TestCurrentUser(),
            cajaService,
            auditoria,
            NullLogger<VentaService>.Instance);

    private static CrearVentaRequest CreateVentaRequest() => new()
    {
        IdCliente = 1,
        Detalles = new List<DetalleVentaRequest>
        {
            new() { IdProducto = 1, Cantidad = 2, PrecioUnitario = 100m }
        },
        Pagos = new List<PagoRequest>
        {
            new() { MetodoPago = Enums.MetodoPago.Efectivo, Monto = 200m }
        }
    };

    private static async Task SeedExistingSaleAsync(AppDbContext context)
    {
        context.Ventas.Add(new Venta
        {
            Id = 1,
            Id_negocio = NegocioId,
            IdUsuario = UsuarioId,
            IdCliente = 1,
            FechaVenta = new DateTime(2026, 12, 27, 11, 0, 0, DateTimeKind.Utc),
            TotalVenta = 200m,
            Anulada = false
        });
        context.DetallesVenta.Add(new DetalleVenta
        {
            Id = 1,
            IdVenta = 1,
            IdProducto = 1,
            Cantidad = 2,
            PrecioUnitario = 100m
        });
        context.Pagos.Add(new Pago
        {
            Id = 1,
            IdVenta = 1,
            MetodoPago = Enums.MetodoPago.Efectivo,
            Monto = 200m
        });
        context.MovimientosCaja.Add(new MovimientoCaja
        {
            Id = 1,
            Id_caja = 1,
            Id_negocio = NegocioId,
            Tipo = "Ingreso",
            Monto = 200m,
            Descripcion = "Venta #1",
            Fecha = new DateTime(2026, 12, 27, 11, 0, 0, DateTimeKind.Utc),
            Id_usuario = UsuarioId
        });
        var producto = await context.Productos.SingleAsync(p => p.Id == 1);
        producto.StockActual = 8;
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task CrearVentaAsync_CuandoFallaMovimientoCaja_NoDejaVentaNiStockParcial()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;

        var service = CreateVentaService(
            context,
            new FailingCashMovementCajaService(),
            CreateAuditoriaMock().Object);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CrearVentaAsync(CreateVentaRequest(), CancellationToken.None));

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);

        Assert.Equal(0, await verificar.Ventas.CountAsync());
        Assert.Equal(0, await verificar.DetallesVenta.CountAsync());
        Assert.Equal(0, await verificar.Pagos.CountAsync());
        Assert.Equal(0, await verificar.MovimientosStock.CountAsync());
        Assert.Equal(0, await verificar.MovimientosCaja.CountAsync());
        Assert.Equal(10, (await verificar.Productos.SingleAsync()).StockActual);
    }

    [Fact]
    public async Task CrearVentaAsync_CuandoCajaFunciona_GuardaVentaYMovimientoJuntos()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;

        var currentUser = new TestCurrentUser();
        var auditoria = CreateAuditoriaMock();
        var cajaService = new CajaService(context, currentUser, auditoria.Object);
        var service = CreateVentaService(context, cajaService, auditoria.Object);

        var result = await service.CrearVentaAsync(CreateVentaRequest(), CancellationToken.None);

        Assert.Equal(200m, result.TotalVenta);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);

        var venta = await verificar.Ventas.SingleAsync();
        Assert.Equal(200m, venta.TotalVenta);
        Assert.Single(await verificar.DetallesVenta.ToListAsync());
        Assert.Single(await verificar.Pagos.ToListAsync());
        Assert.Single(await verificar.MovimientosStock.ToListAsync());
        Assert.Equal(8, (await verificar.Productos.SingleAsync()).StockActual);

        var movimiento = await verificar.MovimientosCaja.SingleAsync();
        Assert.Equal("Ingreso", movimiento.Tipo);
        Assert.Equal(200m, movimiento.Monto);
        Assert.Equal($"Venta #{venta.Id}", movimiento.Descripcion);
        Assert.Equal(1, movimiento.Id_caja);
        Assert.Equal(NegocioId, movimiento.Id_negocio);
        Assert.Equal(UsuarioId, movimiento.Id_usuario);
    }

    [Fact]
    public async Task AnularVentaAsync_CuandoFallaMovimientoCaja_NoDejaVentaAnuladaNiStockRevertido()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        await SeedExistingSaleAsync(context);

        var service = CreateVentaService(
            context,
            new FailingCashMovementCajaService(),
            CreateAuditoriaMock().Object);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.AnularVentaAsync(1, new AnularVentaRequest { Motivo = "Error" }, CancellationToken.None));

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);

        var venta = await verificar.Ventas.SingleAsync();
        Assert.False(venta.Anulada);
        Assert.Null(venta.IdUsuarioModificador);
        Assert.Equal(8, (await verificar.Productos.SingleAsync()).StockActual);
        Assert.Equal(0, await verificar.MovimientosStock.CountAsync());
        var movimiento = await verificar.MovimientosCaja.SingleAsync();
        Assert.Equal("Ingreso", movimiento.Tipo);
    }

    [Fact]
    public async Task AnularVentaAsync_CuandoCajaFunciona_AnulaYRegistraEgresoJuntos()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        await SeedExistingSaleAsync(context);

        var currentUser = new TestCurrentUser();
        var auditoria = CreateAuditoriaMock();
        var cajaService = new CajaService(context, currentUser, auditoria.Object);
        var service = CreateVentaService(context, cajaService, auditoria.Object);

        var result = await service.AnularVentaAsync(1, new AnularVentaRequest { Motivo = "Error" }, CancellationToken.None);

        Assert.Equal("Anulada", result.Estado);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);

        var venta = await verificar.Ventas.SingleAsync();
        Assert.True(venta.Anulada);
        Assert.Equal(UsuarioId, venta.IdUsuarioModificador);
        Assert.Equal(10, (await verificar.Productos.SingleAsync()).StockActual);
        var movimientoStock = await verificar.MovimientosStock.SingleAsync();
        Assert.Equal(Enums.TipoMovimiento.VentaAnulacion, movimientoStock.TipoMovimiento);

        var movimientosCaja = await verificar.MovimientosCaja.OrderBy(m => m.Id).ToListAsync();
        Assert.Equal(2, movimientosCaja.Count);
        var egreso = movimientosCaja[1];
        Assert.Equal("Egreso", egreso.Tipo);
        Assert.Equal(200m, egreso.Monto);
        Assert.Equal("Anulación de Venta #1", egreso.Descripcion);
        Assert.Equal(1, egreso.Id_caja);
        Assert.Equal(NegocioId, egreso.Id_negocio);
        Assert.Equal(UsuarioId, egreso.Id_usuario);
    }
}
