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
/// Independent verifier probes for venta-caja-transaccion (S1/S2/S3).
/// Real SQLite transactions + real CajaService; failure injected at DB level and via closed caja.
/// </summary>
public class VerifierVentaCajaProbes
{
    private const int NegocioId = 1;
    private const int UsuarioId = 1;

    private sealed class ProbeCurrentUser : ICurrentUserService
    {
        public int UserId => 1;
        public int NegocioId => 1;
        public string Rol => "Due\u00f1o";
    }

    /// <summary>Simula la caja que se cierra entre la validacion inicial y el registro del movimiento.</summary>
    private sealed class CajaCerradaTrasValidarService : ICajaService
    {
        private readonly ICajaService _inner;
        public CajaCerradaTrasValidarService(ICajaService inner) => _inner = inner;
        public Task<bool> TieneCajaAbiertaAsync(int negocioId, CancellationToken ct = default) => Task.FromResult(true);
        public Task<MovimientoCajaResponse> AgregarMovimientoAsync(AgregarMovimientoCajaRequest request, int userId, int negocioId, CancellationToken ct = default)
            => _inner.AgregarMovimientoAsync(request, userId, negocioId, ct);
        public Task<CajaResponse> AbrirCajaAsync(AperturaCajaRequest request, int userId, int negocioId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<CajaResponse> CerrarCajaAsync(CierreCajaRequest request, int userId, int negocioId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<EstadoCajaResponse> ObtenerEstadoCajaAsync(int negocioId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IEnumerable<MovimientoCajaResponse>> ObtenerMovimientosAsync(int cajaId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IEnumerable<MovimientoCajaResponse>> ObtenerMovimientosAsync(int cajaId, int negocioId, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<GananciaCajaResponse> ObtenerGananciaAsync(int cajaId, int negocioId, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private static AppDbContext CreateContext(SqliteConnection connection)
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);

    private static async Task<(SqliteConnection Connection, AppDbContext Context)> SeedAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var context = CreateContext(connection);
        await context.Database.EnsureCreatedAsync();

        context.Negocios.Add(new Negocio
        {
            Id = NegocioId,
            Nombre = "Cerrajeria Don Jose",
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
            Apellido = "Perez",
            Email = "ana@test.com",
            PasswordHash = "hash",
            Rol = Enums.RolUsuario.Due\u00f1o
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

    private static VentaService CreateVentaService(AppDbContext context, ICajaService cajaService, IAuditoriaService auditoria)
        => new(context, new ProbeCurrentUser(), cajaService, auditoria, NullLogger<VentaService>.Instance);

    private static CrearVentaRequest CreateVentaRequest() => new()
    {
        IdCliente = 1,
        Detalles = new List<DetalleVentaRequest> { new() { IdProducto = 1, Cantidad = 2, PrecioUnitario = 100m } },
        Pagos = new List<PagoRequest> { new() { MetodoPago = Enums.MetodoPago.Efectivo, Monto = 200m } }
    };

    private static async Task AssertNoSaleArtifactsAsync(SqliteConnection connection)
    {
        await using var verificar = CreateContext(connection);
        Assert.Equal(0, await verificar.Ventas.CountAsync());
        Assert.Equal(0, await verificar.DetallesVenta.CountAsync());
        Assert.Equal(0, await verificar.Pagos.CountAsync());
        Assert.Equal(0, await verificar.MovimientosStock.CountAsync());
        Assert.Equal(0, await verificar.MovimientosCaja.CountAsync());
        Assert.Equal(10, (await verificar.Productos.SingleAsync()).StockActual);
    }

    [Fact]
    public async Task Probe_S1_FalloDeCajaEnBaseDeDatos_RevierteVentaCompletaYPropagaError()
    {
        var (connection, context) = await SeedAsync();
        await using var _ = connection;

        var tableName = context.Model.FindEntityType(typeof(MovimientoCaja))!.GetTableName();
        await context.Database.ExecuteSqlRawAsync(
            $"CREATE TRIGGER fail_mov_caja BEFORE INSERT ON \"{tableName}\" WHEN NEW.Descripcion LIKE 'Venta #%' " +
            "BEGIN SELECT RAISE(ABORT, 'fallo simulado de caja'); END;");

        var currentUser = new ProbeCurrentUser();
        var auditoria = CreateAuditoriaMock();
        var cajaService = new CajaService(context, currentUser, auditoria.Object);
        var service = CreateVentaService(context, cajaService, auditoria.Object);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(
            () => service.CrearVentaAsync(CreateVentaRequest(), CancellationToken.None));
        Assert.Contains("fallo simulado de caja", ex.InnerException?.Message ?? ex.ToString());

        auditoria.Verify(a => a.RegistrarAsync(
            It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>(),
            It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);

        await context.DisposeAsync();
        await AssertNoSaleArtifactsAsync(connection);
    }

    [Fact]
    public async Task Probe_S1_CajaCerradaTrasValidar_RevierteVentaCompletaYPropagaError()
    {
        var (connection, context) = await SeedAsync();
        await using var _ = connection;

        var caja = await context.Cajas.SingleAsync(c => c.Id == 1);
        caja.Estado = "Cerrada";
        await context.SaveChangesAsync();

        var currentUser = new ProbeCurrentUser();
        var auditoria = CreateAuditoriaMock();
        var realCaja = new CajaService(context, currentUser, auditoria.Object);
        var service = CreateVentaService(context, new CajaCerradaTrasValidarService(realCaja), auditoria.Object);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CrearVentaAsync(CreateVentaRequest(), CancellationToken.None));
        Assert.Equal("No hay una caja abierta para agregar movimientos.", ex.Message);

        auditoria.Verify(a => a.RegistrarAsync(
            It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>(),
            It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);

        await context.DisposeAsync();
        await AssertNoSaleArtifactsAsync(connection);
    }

    [Fact]
    public async Task Probe_S2_AnularConCajaCerrada_NoAnulaNiRevierteStockNiAudita()
    {
        var (connection, context) = await SeedAsync();
        await using var _ = connection;
        await SeedExistingSaleAsync(context);

        var caja = await context.Cajas.SingleAsync(c => c.Id == 1);
        caja.Estado = "Cerrada";
        await context.SaveChangesAsync();

        var currentUser = new ProbeCurrentUser();
        var auditoria = CreateAuditoriaMock();
        var cajaService = new CajaService(context, currentUser, auditoria.Object);
        var service = CreateVentaService(context, cajaService, auditoria.Object);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.AnularVentaAsync(1, new AnularVentaRequest { Motivo = "Error" }, CancellationToken.None));
        Assert.Equal("No hay una caja abierta para agregar movimientos.", ex.Message);

        auditoria.Verify(a => a.RegistrarAsync(
            It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>(),
            It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);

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
    public async Task Probe_S2_AnularExitoso_AuditaUnaVezYEgresoFluyeAGananciaCero()
    {
        var (connection, context) = await SeedAsync();
        await using var _ = connection;
        await SeedExistingSaleAsync(context);

        var currentUser = new ProbeCurrentUser();
        var auditoria = CreateAuditoriaMock();
        var cajaService = new CajaService(context, currentUser, auditoria.Object);
        var service = CreateVentaService(context, cajaService, auditoria.Object);

        var result = await service.AnularVentaAsync(1, new AnularVentaRequest { Motivo = "Error" }, CancellationToken.None);
        Assert.Equal("Anulada", result.Estado);

        auditoria.Verify(a => a.RegistrarAsync(
            "Venta", 1, "UPDATE", It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);

        var ganancia = await cajaService.ObtenerGananciaAsync(1, NegocioId, CancellationToken.None);
        Assert.Equal(0m, ganancia.Ganancia);
        Assert.Equal(0, ganancia.VentasCantidad);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        var venta = await verificar.Ventas.SingleAsync();
        Assert.True(venta.Anulada);
        Assert.Equal(10, (await verificar.Productos.SingleAsync()).StockActual);
        Assert.Equal(1, await verificar.MovimientosStock.CountAsync());
        var movimientos = await verificar.MovimientosCaja.OrderBy(m => m.Id).ToListAsync();
        Assert.Equal(2, movimientos.Count);
        Assert.Equal("Egreso", movimientos[1].Tipo);
        Assert.Equal(200m, movimientos[1].Monto);
        Assert.Equal(1, movimientos[1].Id_caja);
    }

    [Fact]
    public async Task Probe_S1_CrearExitoso_AuditaUnaVezYMovimientoIngresoFluyeAGanancia()
    {
        var (connection, context) = await SeedAsync();
        await using var _ = connection;

        var currentUser = new ProbeCurrentUser();
        var auditoria = CreateAuditoriaMock();
        var cajaService = new CajaService(context, currentUser, auditoria.Object);
        var service = CreateVentaService(context, cajaService, auditoria.Object);

        var result = await service.CrearVentaAsync(CreateVentaRequest(), CancellationToken.None);
        Assert.Equal(200m, result.TotalVenta);

        auditoria.Verify(a => a.RegistrarAsync(
            "Venta", result.Id, "CREATE", It.IsAny<object?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);

        var ganancia = await cajaService.ObtenerGananciaAsync(1, NegocioId, CancellationToken.None);
        Assert.Equal(100m, ganancia.Ganancia);
        Assert.Equal(1, ganancia.VentasCantidad);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        var venta = await verificar.Ventas.SingleAsync();
        Assert.Equal(200m, venta.TotalVenta);
        var movimiento = await verificar.MovimientosCaja.SingleAsync();
        Assert.Equal("Ingreso", movimiento.Tipo);
        Assert.Equal(200m, movimiento.Monto);
        Assert.Equal($"Venta #{venta.Id}", movimiento.Descripcion);
        Assert.Equal(8, (await verificar.Productos.SingleAsync()).StockActual);
    }
}
