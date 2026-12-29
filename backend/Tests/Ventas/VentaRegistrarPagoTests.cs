using API.Controllers.Ventas;
using API.Data;
using API.DTO.Request.Caja;
using API.DTO.Request.Ventas;
using API.DTO.Response.Caja;
using API.DTO.Response.Ventas;
using API.Models;
using API.Services.Auditoria;
using API.Services.Caja;
using API.Services.Common;
using API.Services.Ventas;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace API.Tests.Ventas;

/// <summary>
/// Cobro posterior de una venta fiada (S3): POST /api/v1/ventas/{id}/pagos.
/// Crea Pago + MovimientoCaja Ingreso en la caja abierta, dentro de una transacción.
/// </summary>
public class VentaRegistrarPagoTests
{
    private const int NegocioId = 1;
    private const int UsuarioId = 1;
    private const int CajaId = 1;
    private const int ClienteFiadoId = 2;

    private sealed class TestCurrentUser : ICurrentUserService
    {
        public int UserId => VentaRegistrarPagoTests.UsuarioId;
        public int NegocioId => VentaRegistrarPagoTests.NegocioId;
        public string Rol => "Dueño";
    }

    private sealed class SuperAdminCurrentUser : ICurrentUserService
    {
        public int UserId => 99;
        public int NegocioId => 0;
        public string Rol => "SuperAdmin";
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
        context.Clientes.AddRange(
            new Cliente
            {
                Id = 1,
                Id_negocio = NegocioId,
                Nombre = "Consumidor Final",
                FechaAlta = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Activo = true,
                PermiteFiado = false
            },
            new Cliente
            {
                Id = ClienteFiadoId,
                Id_negocio = NegocioId,
                Nombre = "Juan Pérez",
                FechaAlta = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Activo = true,
                PermiteFiado = true,
                LimiteCredito = 1000m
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
            Id = CajaId,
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
        => new(
            context,
            new TestCurrentUser(),
            cajaService,
            auditoria,
            NullLogger<VentaService>.Instance);

    private static VentaService CreateVentaService(AppDbContext context, IAuditoriaService auditoria)
    {
        var cajaService = new CajaService(context, new TestCurrentUser(), auditoria);
        return CreateVentaService(context, cajaService, auditoria);
    }

    private static CrearVentaRequest CreateSaleRequest(decimal total = 200m, params (Enums.MetodoPago Metodo, decimal Monto)[] pagos)
    {
        var request = new CrearVentaRequest
        {
            IdCliente = ClienteFiadoId,
            Detalles = new List<DetalleVentaRequest>
            {
                new() { IdProducto = 1, Cantidad = 2, PrecioUnitario = total / 2m }
            }
        };

        foreach (var (metodo, monto) in pagos)
        {
            request.Pagos.Add(new PagoRequest { MetodoPago = metodo, Monto = monto });
        }

        return request;
    }

    private static RegistrarPagoVentaRequest Pay(decimal monto, Enums.MetodoPago metodo = Enums.MetodoPago.Efectivo)
        => new() { MetodoPago = metodo, Monto = monto };

    [Fact]
    public async Task RegistrarPagoVentaAsync_PagoParcial_CreaPagoMovimientoYActualizaSaldo()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var auditoria = CreateAuditoriaMock();
        var service = CreateVentaService(context, auditoria.Object);
        var venta = await service.CrearVentaAsync(
            CreateSaleRequest(200m, (Enums.MetodoPago.Efectivo, 80m)),
            CancellationToken.None);

        var result = await service.RegistrarPagoVentaAsync(
            venta.Id,
            Pay(50m, Enums.MetodoPago.TransferenciaBancaria),
            CancellationToken.None);

        Assert.Equal(50m, result.Monto);
        Assert.Equal(Enums.MetodoPago.TransferenciaBancaria, result.MetodoPago);
        Assert.Equal("TransferenciaBancaria", result.MetodoPagoNombre);
        Assert.NotNull(result.FechaPago);
        Assert.Equal(CajaId, result.IdCaja);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);

        var pagos = await verificar.Pagos.OrderBy(p => p.Id).ToListAsync();
        Assert.Equal(2, pagos.Count);
        var nuevo = pagos[1];
        Assert.Equal(50m, nuevo.Monto);
        Assert.Equal(Enums.MetodoPago.TransferenciaBancaria, nuevo.MetodoPago);
        Assert.Equal(UsuarioId, nuevo.IdUsuario);
        Assert.Equal(CajaId, nuevo.IdCaja);
        Assert.NotNull(nuevo.FechaPago);

        var movimientos = await verificar.MovimientosCaja.OrderBy(m => m.Id).ToListAsync();
        Assert.Equal(2, movimientos.Count);
        Assert.Equal("Ingreso", movimientos[1].Tipo);
        Assert.Equal(50m, movimientos[1].Monto);
        Assert.Equal($"Cobro Venta #{venta.Id}", movimientos[1].Descripcion);
        Assert.Equal(CajaId, movimientos[1].Id_caja);

        var actualizada = await CreateVentaService(verificar, auditoria.Object)
            .ObtenerVentaPorIdAsync(venta.Id, CancellationToken.None);
        Assert.NotNull(actualizada);
        Assert.Equal(130m, actualizada!.TotalPagado);
        Assert.Equal(70m, actualizada.SaldoPendiente);

        auditoria.Verify(
            a => a.RegistrarAsync(
                "Venta",
                venta.Id,
                "PAGO",
                It.IsAny<object?>(),
                It.IsAny<object?>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task RegistrarPagoVentaAsync_SinCajaAbierta_FallaYNoCreaPagoNiMovimiento()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context, CreateAuditoriaMock().Object);
        var venta = await service.CrearVentaAsync(
            CreateSaleRequest(200m, (Enums.MetodoPago.Efectivo, 80m)),
            CancellationToken.None);

        var caja = await context.Cajas.SingleAsync(c => c.Id == CajaId);
        caja.Estado = "Cerrada";
        await context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RegistrarPagoVentaAsync(venta.Id, Pay(20m), CancellationToken.None));

        Assert.Contains("caja abierta", ex.Message, StringComparison.OrdinalIgnoreCase);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        Assert.Equal(1, await verificar.Pagos.CountAsync());
        Assert.Equal(1, await verificar.MovimientosCaja.CountAsync());
    }

    [Fact]
    public async Task RegistrarPagoVentaAsync_MontoMayorAlSaldoPendiente_EsRechazado()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context, CreateAuditoriaMock().Object);
        var venta = await service.CrearVentaAsync(
            CreateSaleRequest(200m, (Enums.MetodoPago.Efectivo, 80m)),
            CancellationToken.None);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RegistrarPagoVentaAsync(venta.Id, Pay(120.01m), CancellationToken.None));

        Assert.Contains("supera el saldo pendiente", ex.Message, StringComparison.OrdinalIgnoreCase);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        Assert.Equal(1, await verificar.Pagos.CountAsync());
        Assert.Equal(1, await verificar.MovimientosCaja.CountAsync());
    }

    [Fact]
    public async Task RegistrarPagoVentaAsync_VentaCompletamentePagada_EsRechazada()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context, CreateAuditoriaMock().Object);
        var venta = await service.CrearVentaAsync(
            CreateSaleRequest(200m, (Enums.MetodoPago.Efectivo, 200m)),
            CancellationToken.None);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RegistrarPagoVentaAsync(venta.Id, Pay(10m), CancellationToken.None));

        Assert.Contains("pagada", ex.Message, StringComparison.OrdinalIgnoreCase);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        Assert.Equal(1, await verificar.Pagos.CountAsync());
        Assert.Equal(1, await verificar.MovimientosCaja.CountAsync());
    }

    [Fact]
    public async Task RegistrarPagoVentaAsync_VentaAnulada_EsRechazada()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context, CreateAuditoriaMock().Object);
        var venta = await service.CrearVentaAsync(
            CreateSaleRequest(200m, (Enums.MetodoPago.Efectivo, 80m)),
            CancellationToken.None);
        await service.AnularVentaAsync(
            venta.Id,
            new AnularVentaRequest { Motivo = "Error de carga" },
            CancellationToken.None);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RegistrarPagoVentaAsync(venta.Id, Pay(10m), CancellationToken.None));

        Assert.Contains("anulada", ex.Message, StringComparison.OrdinalIgnoreCase);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        Assert.Equal(1, await verificar.Pagos.CountAsync());
        Assert.Equal(2, await verificar.MovimientosCaja.CountAsync());
    }

    [Fact]
    public async Task RegistrarPagoVentaAsync_VentaInexistente_EsRechazada()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context, CreateAuditoriaMock().Object);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RegistrarPagoVentaAsync(999, Pay(10m), CancellationToken.None));

        Assert.Contains("no encontrada", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RegistrarPagoVentaAsync_VentaDeOtroNegocio_EsRechazada()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        context.Negocios.Add(new Negocio
        {
            Id = 2,
            Nombre = "Otra Cerrajería",
            CUIT = "20-99999999-9",
            Direccion = "Calle 2",
            Estado = Enums.EstadoNegocio.Activo,
            Tipo = Enums.TipoNegocio.Cerrajeria,
            FechaInicioActividades = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        });
        context.Usuarios.Add(new Usuario
        {
            Id = 2,
            Id_negocio = 2,
            Nombre = "Otro",
            Apellido = "Dueño",
            Email = "otro@test.com",
            PasswordHash = "hash",
            Rol = Enums.RolUsuario.Dueño
        });
        context.Clientes.Add(new Cliente
        {
            Id = 20,
            Id_negocio = 2,
            Nombre = "Cliente Ajeno",
            FechaAlta = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Activo = true
        });
        context.Cajas.Add(new API.Models.Caja
        {
            Id = 20,
            Id_negocio = 2,
            Id_usuario_apertura = 2,
            FechaApertura = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc),
            MontoInicial = 0m,
            Estado = "Abierta"
        });
        context.Ventas.Add(new Venta
        {
            Id = 99,
            Id_negocio = 2,
            IdUsuario = 2,
            IdCliente = 20,
            IdCaja = 20,
            FechaVenta = new DateTime(2026, 12, 27, 11, 0, 0, DateTimeKind.Utc),
            TotalVenta = 100m,
            Anulada = false
        });
        await context.SaveChangesAsync();
        var service = CreateVentaService(context, CreateAuditoriaMock().Object);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RegistrarPagoVentaAsync(99, Pay(10m), CancellationToken.None));

        Assert.Contains("no encontrada", ex.Message, StringComparison.OrdinalIgnoreCase);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        Assert.Equal(0, await verificar.Pagos.CountAsync());
    }

    [Fact]
    public async Task RegistrarPagoVentaAsync_SiFallaMovimientoCaja_ReviertePago()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var auditoria = CreateAuditoriaMock().Object;
        var service = CreateVentaService(context, auditoria);
        var venta = await service.CrearVentaAsync(
            CreateSaleRequest(200m, (Enums.MetodoPago.Efectivo, 80m)),
            CancellationToken.None);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        var failingService = CreateVentaService(verificar, new FailingCashMovementCajaService(), auditoria);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failingService.RegistrarPagoVentaAsync(venta.Id, Pay(20m), CancellationToken.None));

        await verificar.DisposeAsync();
        await using var final = CreateContext(connection);
        Assert.Equal(1, await final.Pagos.CountAsync());
        Assert.Equal(1, await final.MovimientosCaja.CountAsync());
    }

    [Fact]
    public async Task RegistrarPagoVentaAsync_MultiplesPagos_AcumulanHastaSaldoCero()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context, CreateAuditoriaMock().Object);
        var venta = await service.CrearVentaAsync(
            CreateSaleRequest(200m, (Enums.MetodoPago.Efectivo, 80m)),
            CancellationToken.None);

        await service.RegistrarPagoVentaAsync(venta.Id, Pay(70m, Enums.MetodoPago.TarjetaDebito), CancellationToken.None);
        var ultimo = await service.RegistrarPagoVentaAsync(venta.Id, Pay(50m, Enums.MetodoPago.MercadoPago), CancellationToken.None);

        Assert.Equal(50m, ultimo.Monto);
        Assert.Equal(Enums.MetodoPago.MercadoPago, ultimo.MetodoPago);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RegistrarPagoVentaAsync(venta.Id, Pay(0.01m), CancellationToken.None));
        Assert.Contains("pagada", ex.Message, StringComparison.OrdinalIgnoreCase);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        Assert.Equal(3, await verificar.Pagos.CountAsync());
        var movimientos = await verificar.MovimientosCaja.OrderBy(m => m.Id).ToListAsync();
        Assert.Equal(3, movimientos.Count);
        Assert.All(movimientos, m => Assert.Equal("Ingreso", m.Tipo));
        Assert.Equal(200m, movimientos.Sum(m => m.Monto));
    }

    [Fact]
    public void RegistrarPagoVentaValidator_Valido()
    {
        var validator = new RegistrarPagoVentaValidator();

        var result = validator.Validate(Pay(10m));

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void RegistrarPagoVentaValidator_MontoNoPositivo_EsInvalido(decimal monto)
    {
        var validator = new RegistrarPagoVentaValidator();

        var result = validator.Validate(Pay(monto));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "Monto");
    }

    [Fact]
    public void RegistrarPagoVentaValidator_MetodoInvalido_EsInvalido()
    {
        var validator = new RegistrarPagoVentaValidator();

        var result = validator.Validate(Pay(10m, (Enums.MetodoPago)99));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "MetodoPago");
    }

    private static VentaController CreateController(
        Mock<IVentaService> ventaService,
        ICurrentUserService currentUser)
    {
        var comprobanteService = new Mock<IComprobanteVentaService>();
        return new VentaController(ventaService.Object, comprobanteService.Object, currentUser);
    }

    [Fact]
    public async Task RegistrarPago_Exitoso_DevuelveCreated201()
    {
        var ventaService = new Mock<IVentaService>();
        var esperado = new PagoResponse
        {
            Id = 7,
            MetodoPago = Enums.MetodoPago.Efectivo,
            MetodoPagoNombre = "Efectivo",
            Monto = 30m,
            FechaPago = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc),
            IdCaja = CajaId
        };
        ventaService
            .Setup(s => s.RegistrarPagoVentaAsync(10, It.IsAny<RegistrarPagoVentaRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(esperado);
        var controller = CreateController(ventaService, new TestCurrentUser());

        var result = await controller.RegistrarPago(10, Pay(30m), CancellationToken.None);

        var created = Assert.IsType<CreatedAtActionResult>(result);
        Assert.Equal(201, created.StatusCode);
        Assert.Same(esperado, created.Value);
    }

    [Fact]
    public async Task RegistrarPago_VentaInexistente_DevuelveNotFound()
    {
        var ventaService = new Mock<IVentaService>();
        ventaService
            .Setup(s => s.RegistrarPagoVentaAsync(10, It.IsAny<RegistrarPagoVentaRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Venta no encontrada"));
        var controller = CreateController(ventaService, new TestCurrentUser());

        var result = await controller.RegistrarPago(10, Pay(30m), CancellationToken.None);

        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task RegistrarPago_ErrorDeNegocio_DevuelveBadRequest()
    {
        var ventaService = new Mock<IVentaService>();
        ventaService
            .Setup(s => s.RegistrarPagoVentaAsync(10, It.IsAny<RegistrarPagoVentaRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("La venta ya está completamente pagada."));
        var controller = CreateController(ventaService, new TestCurrentUser());

        var result = await controller.RegistrarPago(10, Pay(30m), CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task RegistrarPago_SuperAdmin_Devuelve403()
    {
        var ventaService = new Mock<IVentaService>();
        var controller = CreateController(ventaService, new SuperAdminCurrentUser());

        var result = await controller.RegistrarPago(10, Pay(30m), CancellationToken.None);

        var objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(403, objectResult.StatusCode);
        ventaService.Verify(
            s => s.RegistrarPagoVentaAsync(It.IsAny<int>(), It.IsAny<RegistrarPagoVentaRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
