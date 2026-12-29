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
/// Fiado con pago parcial (seña) y 100% fiado sobre la opción A:
/// Venta.TotalVenta es la obligación y Pago es la plata real cobrada.
/// El movimiento de caja de la venta ingresa solo lo cobrado.
/// </summary>
public class VentaFiadoTests
{
    private const int NegocioId = 1;
    private const int UsuarioId = 1;
    private const int CajaId = 1;
    private const int ClienteConsumidorFinalId = 1;
    private const int ClienteFiadoId = 2;
    private const int ClienteSinLimiteId = 3;

    private sealed class TestCurrentUser : ICurrentUserService
    {
        public int UserId => VentaFiadoTests.UsuarioId;
        public int NegocioId => VentaFiadoTests.NegocioId;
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
        context.Clientes.AddRange(
            new Cliente
            {
                Id = ClienteConsumidorFinalId,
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
            },
            new Cliente
            {
                Id = ClienteSinLimiteId,
                Id_negocio = NegocioId,
                Nombre = "María Sin Límite",
                FechaAlta = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Activo = true,
                PermiteFiado = true,
                LimiteCredito = null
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

    private static VentaService CreateVentaService(AppDbContext context)
    {
        var auditoria = CreateAuditoriaMock();
        var cajaService = new CajaService(context, new TestCurrentUser(), auditoria.Object);
        return CreateVentaService(context, cajaService, auditoria.Object);
    }

    private static CrearVentaRequest CreateRequest(
        int? idCliente,
        decimal totalDetalle = 200m,
        params (Enums.MetodoPago Metodo, decimal Monto)[] pagos)
    {
        var request = new CrearVentaRequest
        {
            IdCliente = idCliente,
            Detalles = new List<DetalleVentaRequest>
            {
                new() { IdProducto = 1, Cantidad = 2, PrecioUnitario = totalDetalle / 2m }
            }
        };

        foreach (var (metodo, monto) in pagos)
        {
            request.Pagos.Add(new PagoRequest { MetodoPago = metodo, Monto = monto });
        }

        return request;
    }

    private static async Task SeedExistingDebtSaleAsync(AppDbContext context, decimal total, decimal paid)
    {
        context.Ventas.Add(new Venta
        {
            Id = 50,
            Id_negocio = NegocioId,
            IdUsuario = UsuarioId,
            IdCliente = ClienteFiadoId,
            IdCaja = CajaId,
            FechaVenta = new DateTime(2026, 12, 27, 11, 0, 0, DateTimeKind.Utc),
            TotalVenta = total,
            Anulada = false
        });
        context.Pagos.Add(new Pago
        {
            Id = 50,
            IdVenta = 50,
            MetodoPago = Enums.MetodoPago.Efectivo,
            Monto = paid,
            FechaPago = new DateTime(2026, 12, 27, 11, 0, 0, DateTimeKind.Utc),
            IdUsuario = UsuarioId,
            IdCaja = CajaId
        });
        await context.SaveChangesAsync();
    }

    [Fact]
    public async Task CrearVentaAsync_FiadoParcial_RegistraPagoMetadataYMovimientoPorLoCobrado()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context);

        var result = await service.CrearVentaAsync(
            CreateRequest(ClienteFiadoId, 200m, (Enums.MetodoPago.Efectivo, 80m)),
            CancellationToken.None);

        Assert.Equal(200m, result.TotalVenta);
        Assert.Equal(80m, result.TotalPagado);
        Assert.Equal(120m, result.SaldoPendiente);
        var pagoResponse = Assert.Single(result.Pagos);
        Assert.Equal(80m, pagoResponse.Monto);
        Assert.Equal(CajaId, pagoResponse.IdCaja);
        Assert.NotNull(pagoResponse.FechaPago);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);

        var venta = await verificar.Ventas.SingleAsync();
        Assert.Equal(CajaId, venta.IdCaja);
        var pago = await verificar.Pagos.SingleAsync();
        Assert.Equal(80m, pago.Monto);
        Assert.Equal(venta.FechaVenta, pago.FechaPago);
        Assert.Equal(UsuarioId, pago.IdUsuario);
        Assert.Equal(CajaId, pago.IdCaja);
        var movimiento = await verificar.MovimientosCaja.SingleAsync();
        Assert.Equal("Ingreso", movimiento.Tipo);
        Assert.Equal(80m, movimiento.Monto);
        Assert.Equal($"Venta #{venta.Id}", movimiento.Descripcion);
        Assert.Equal(CajaId, movimiento.Id_caja);
        Assert.Equal(8, (await verificar.Productos.SingleAsync()).StockActual);
    }

    [Fact]
    public async Task CrearVentaAsync_CienPorCientoFiado_SinLimite_NoCreaPagoNiMovimientoCaja()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context);

        var result = await service.CrearVentaAsync(
            CreateRequest(ClienteSinLimiteId, 200m),
            CancellationToken.None);

        Assert.Equal(200m, result.TotalVenta);
        Assert.Equal(0m, result.TotalPagado);
        Assert.Equal(200m, result.SaldoPendiente);
        Assert.Empty(result.Pagos);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);

        var venta = await verificar.Ventas.SingleAsync();
        Assert.Equal(CajaId, venta.IdCaja);
        Assert.Equal(200m, venta.TotalVenta);
        Assert.Equal(0, await verificar.Pagos.CountAsync());
        Assert.Equal(0, await verificar.MovimientosCaja.CountAsync());
        Assert.Equal(8, (await verificar.Productos.SingleAsync()).StockActual);
    }

    [Fact]
    public async Task CrearVentaAsync_FiadoParcial_ConsumidorFinal_EsRechazado()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CrearVentaAsync(
                CreateRequest(null, 200m, (Enums.MetodoPago.Efectivo, 100m)),
                CancellationToken.None));

        Assert.Contains("fiado", ex.Message, StringComparison.OrdinalIgnoreCase);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        Assert.Equal(0, await verificar.Ventas.CountAsync());
        Assert.Equal(0, await verificar.Pagos.CountAsync());
        Assert.Equal(0, await verificar.MovimientosCaja.CountAsync());
        Assert.Equal(10, (await verificar.Productos.SingleAsync()).StockActual);
    }

    [Fact]
    public async Task CrearVentaAsync_FiadoParcial_ClienteSinPermiteFiado_EsRechazado()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        context.Clientes.Add(new Cliente
        {
            Id = 4,
            Id_negocio = NegocioId,
            Nombre = "Cliente Común",
            FechaAlta = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            Activo = true,
            PermiteFiado = false
        });
        await context.SaveChangesAsync();
        var service = CreateVentaService(context);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CrearVentaAsync(
                CreateRequest(4, 200m, (Enums.MetodoPago.Efectivo, 50m)),
                CancellationToken.None));

        Assert.Contains("fiado", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await context.Ventas.CountAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
    public async Task CrearVentaAsync_FiadoParcial_LimiteCreditoNoPositivo_Bloquea(decimal limite)
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var cliente = await context.Clientes.SingleAsync(c => c.Id == ClienteFiadoId);
        cliente.LimiteCredito = limite;
        await context.SaveChangesAsync();
        var service = CreateVentaService(context);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CrearVentaAsync(
                CreateRequest(ClienteFiadoId, 200m, (Enums.MetodoPago.Efectivo, 100m)),
                CancellationToken.None));

        Assert.Equal(0, await context.Ventas.CountAsync());
    }

    [Fact]
    public async Task CrearVentaAsync_FiadoParcial_ExcedeCreditoPorDeudaExistente_EsRechazado()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var cliente = await context.Clientes.SingleAsync(c => c.Id == ClienteFiadoId);
        cliente.LimiteCredito = 150m;
        await context.SaveChangesAsync();
        await SeedExistingDebtSaleAsync(context, total: 300m, paid: 200m); // deuda 100
        var service = CreateVentaService(context);

        // Disponible = 150 - 100 = 50; monto fiado = 200 - 140 = 60 -> excede
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CrearVentaAsync(
                CreateRequest(ClienteFiadoId, 200m, (Enums.MetodoPago.Efectivo, 140m)),
                CancellationToken.None));

        Assert.Equal(1, await context.Ventas.CountAsync());
    }

    [Fact]
    public async Task CrearVentaAsync_FiadoParcial_ConDeudaExistenteDentroDelLimite_Permite()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var cliente = await context.Clientes.SingleAsync(c => c.Id == ClienteFiadoId);
        cliente.LimiteCredito = 160m;
        await context.SaveChangesAsync();
        await SeedExistingDebtSaleAsync(context, total: 300m, paid: 200m); // deuda 100
        var service = CreateVentaService(context);

        // Disponible = 160 - 100 = 60; monto fiado = 200 - 140 = 60 -> permitido
        var result = await service.CrearVentaAsync(
            CreateRequest(ClienteFiadoId, 200m, (Enums.MetodoPago.Efectivo, 140m)),
            CancellationToken.None);

        Assert.Equal(60m, result.SaldoPendiente);
        Assert.Equal(2, await context.Ventas.CountAsync());
    }

    [Fact]
    public async Task CrearVentaAsync_TotalmentePagada_ConsumidorFinalNoRequiereFiado()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context);

        var result = await service.CrearVentaAsync(
            CreateRequest(null, 200m, (Enums.MetodoPago.Efectivo, 200m)),
            CancellationToken.None);

        Assert.Equal(200m, result.TotalPagado);
        Assert.Equal(0m, result.SaldoPendiente);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        var movimiento = await verificar.MovimientosCaja.SingleAsync();
        Assert.Equal(200m, movimiento.Monto);
    }

    [Fact]
    public async Task CrearVentaAsync_SumaPagosMayorAlTotal_EsRechazado()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CrearVentaAsync(
                CreateRequest(ClienteFiadoId, 200m, (Enums.MetodoPago.Efectivo, 250m)),
                CancellationToken.None));

        Assert.Equal(0, await context.Ventas.CountAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public async Task CrearVentaAsync_PagoConMontoNoPositivo_EsRechazado(decimal montoInvalido)
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CrearVentaAsync(
                CreateRequest(ClienteFiadoId, 200m,
                    (Enums.MetodoPago.Efectivo, 200m),
                    (Enums.MetodoPago.Efectivo, montoInvalido)),
                CancellationToken.None));

        Assert.Equal(0, await context.Ventas.CountAsync());
    }

    [Fact]
    public async Task CrearVentaAsync_FiadoParcial_CuandoFallaMovimientoCaja_RevierteTodo()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(
            context,
            new FailingCashMovementCajaService(),
            CreateAuditoriaMock().Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.CrearVentaAsync(
                CreateRequest(ClienteFiadoId, 200m, (Enums.MetodoPago.Efectivo, 80m)),
                CancellationToken.None));

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        Assert.Equal(0, await verificar.Ventas.CountAsync());
        Assert.Equal(0, await verificar.Pagos.CountAsync());
        Assert.Equal(0, await verificar.MovimientosCaja.CountAsync());
        Assert.Equal(10, (await verificar.Productos.SingleAsync()).StockActual);
    }

    [Fact]
    public async Task AnularVentaAsync_FiadoParcial_GeneraEgresoPorLoCobrado()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context);
        var venta = await service.CrearVentaAsync(
            CreateRequest(ClienteFiadoId, 200m, (Enums.MetodoPago.Efectivo, 80m)),
            CancellationToken.None);

        var result = await service.AnularVentaAsync(
            venta.Id,
            new AnularVentaRequest { Motivo = "Error de carga" },
            CancellationToken.None);

        Assert.Equal("Anulada", result.Estado);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        var anulada = await verificar.Ventas.SingleAsync();
        Assert.True(anulada.Anulada);
        Assert.Equal(10, (await verificar.Productos.SingleAsync()).StockActual);

        var movimientos = await verificar.MovimientosCaja.OrderBy(m => m.Id).ToListAsync();
        Assert.Equal(2, movimientos.Count);
        Assert.Equal("Ingreso", movimientos[0].Tipo);
        Assert.Equal(80m, movimientos[0].Monto);
        var egreso = movimientos[1];
        Assert.Equal("Egreso", egreso.Tipo);
        Assert.Equal(80m, egreso.Monto);
        Assert.Equal($"Anulación de Venta #{venta.Id}", egreso.Descripcion);
        Assert.Equal(CajaId, egreso.Id_caja);
    }

    [Fact]
    public async Task AnularVentaAsync_CienPorCientoFiado_SinCajaAbierta_NoGeneraEgresoNiFalla()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context);
        var venta = await service.CrearVentaAsync(
            CreateRequest(ClienteSinLimiteId, 200m),
            CancellationToken.None);

        var caja = await context.Cajas.SingleAsync(c => c.Id == CajaId);
        caja.Estado = "Cerrada";
        await context.SaveChangesAsync();

        var result = await service.AnularVentaAsync(
            venta.Id,
            new AnularVentaRequest { Motivo = "Sin cobro" },
            CancellationToken.None);

        Assert.Equal("Anulada", result.Estado);

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        Assert.True((await verificar.Ventas.SingleAsync()).Anulada);
        Assert.Equal(0, await verificar.MovimientosCaja.CountAsync());
        Assert.Equal(10, (await verificar.Productos.SingleAsync()).StockActual);
    }

    [Fact]
    public async Task AnularVentaAsync_FiadoParcial_SinCajaAbierta_FallaYRevierte()
    {
        var (connection, context) = await CreateSeededContextAsync();
        await using var _ = connection;
        var service = CreateVentaService(context);
        var venta = await service.CrearVentaAsync(
            CreateRequest(ClienteFiadoId, 200m, (Enums.MetodoPago.Efectivo, 80m)),
            CancellationToken.None);

        var caja = await context.Cajas.SingleAsync(c => c.Id == CajaId);
        caja.Estado = "Cerrada";
        await context.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.AnularVentaAsync(
                venta.Id,
                new AnularVentaRequest { Motivo = "Error" },
                CancellationToken.None));

        await context.DisposeAsync();
        await using var verificar = CreateContext(connection);
        var persistida = await verificar.Ventas.SingleAsync();
        Assert.False(persistida.Anulada);
        Assert.Null(persistida.IdUsuarioModificador);
        Assert.Equal(8, (await verificar.Productos.SingleAsync()).StockActual);
        Assert.False(await verificar.MovimientosStock.AnyAsync(
            m => m.TipoMovimiento == Enums.TipoMovimiento.VentaAnulacion));
        var movimiento = await verificar.MovimientosCaja.SingleAsync();
        Assert.Equal("Ingreso", movimiento.Tipo);
        Assert.Equal(80m, movimiento.Monto);
    }

    [Fact]
    public void CrearVentaValidator_PagosVacios_EsValido()
    {
        var validator = new CrearVentaValidator();
        var request = CreateRequest(null, 200m);

        var result = validator.Validate(request);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void CrearVentaValidator_SumaPagosMayorAlTotal_EsInvalido()
    {
        var validator = new CrearVentaValidator();
        var request = CreateRequest(ClienteFiadoId, 200m, (Enums.MetodoPago.Efectivo, 201m));

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e =>
            e.ErrorMessage.Contains("superar", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void CrearVentaValidator_PagoMontoNoPositivo_EsInvalido(decimal monto)
    {
        var validator = new CrearVentaValidator();
        var request = CreateRequest(ClienteFiadoId, 200m, (Enums.MetodoPago.Efectivo, monto));

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "Pagos[0].Monto");
    }

    [Fact]
    public void CrearVentaValidator_MetodoPagoInvalido_EsInvalido()
    {
        var validator = new CrearVentaValidator();
        var request = CreateRequest(ClienteFiadoId, 200m, ((Enums.MetodoPago)99, 200m));

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.PropertyName == "Pagos[0].MetodoPago");
    }
}
