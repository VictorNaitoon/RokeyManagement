using API.Data;
using API.Models;
using API.Services.Clientes;
using API.Services.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace API.Tests.Clientes;

/// <summary>
/// Cuenta corriente del cliente (S6): saldo por ventas activas pendientes,
/// límite nullable (null = sin límite), pagos ordenados por fecha efectiva.
/// </summary>
public class ClienteFiadoTests
{
    private const int NegocioId = 1;

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static ClienteService CreateService(AppDbContext context)
        => new(context, Mock.Of<ICurrentUserService>(), NullLogger<ClienteService>.Instance);

    private static async Task<AppDbContext> SeedAsync()
    {
        var context = CreateContext();
        context.Clientes.AddRange(
            new Cliente
            {
                Id = 2,
                Id_negocio = NegocioId,
                Nombre = "Juan Pérez",
                FechaAlta = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Activo = true,
                PermiteFiado = true,
                LimiteCredito = 1000m
            },
            new Cliente
            {
                Id = 3,
                Id_negocio = NegocioId,
                Nombre = "María Sin Límite",
                FechaAlta = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Activo = true,
                PermiteFiado = true,
                LimiteCredito = null
            },
            new Cliente
            {
                Id = 4,
                Id_negocio = NegocioId,
                Nombre = "Cliente Común",
                FechaAlta = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                Activo = true,
                PermiteFiado = false,
                LimiteCredito = null
            });

        context.Ventas.AddRange(
            new Venta
            {
                Id = 1,
                Id_negocio = NegocioId,
                IdUsuario = 1,
                IdCliente = 2,
                FechaVenta = new DateTime(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc),
                TotalVenta = 200m
            },
            new Venta
            {
                Id = 2,
                Id_negocio = NegocioId,
                IdUsuario = 1,
                IdCliente = 2,
                FechaVenta = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc),
                TotalVenta = 200m
            },
            new Venta
            {
                Id = 3,
                Id_negocio = NegocioId,
                IdUsuario = 1,
                IdCliente = 2,
                FechaVenta = new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Utc),
                TotalVenta = 100m,
                Anulada = true
            },
            new Venta
            {
                Id = 4,
                Id_negocio = NegocioId,
                IdUsuario = 1,
                IdCliente = 3,
                FechaVenta = new DateTime(2026, 12, 26, 9, 0, 0, DateTimeKind.Utc),
                TotalVenta = 150m
            },
            new Venta
            {
                Id = 5,
                Id_negocio = NegocioId,
                IdUsuario = 1,
                IdCliente = 4,
                FechaVenta = new DateTime(2026, 12, 25, 9, 0, 0, DateTimeKind.Utc),
                TotalVenta = 100m
            });

        context.Pagos.AddRange(
            new Pago
            {
                Id = 1,
                IdVenta = 1,
                MetodoPago = Enums.MetodoPago.Efectivo,
                Monto = 80m,
                FechaPago = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc),
                IdCaja = 1,
                IdUsuario = 1
            },
            new Pago
            {
                Id = 2,
                IdVenta = 1,
                MetodoPago = Enums.MetodoPago.TransferenciaBancaria,
                Monto = 50m,
                FechaPago = new DateTime(2026, 12, 29, 11, 0, 0, DateTimeKind.Utc),
                IdCaja = 2,
                IdUsuario = 1
            },
            // Pago legacy: sin FechaPago ni IdCaja (fallback a la fecha de la venta)
            new Pago
            {
                Id = 3,
                IdVenta = 1,
                MetodoPago = Enums.MetodoPago.Efectivo,
                Monto = 20m
            },
            new Pago
            {
                Id = 4,
                IdVenta = 2,
                MetodoPago = Enums.MetodoPago.Efectivo,
                Monto = 200m,
                FechaPago = new DateTime(2026, 12, 20, 9, 30, 0, DateTimeKind.Utc),
                IdCaja = 1,
                IdUsuario = 1
            },
            new Pago
            {
                Id = 5,
                IdVenta = 4,
                MetodoPago = Enums.MetodoPago.Efectivo,
                Monto = 50m,
                FechaPago = new DateTime(2026, 12, 28, 15, 0, 0, DateTimeKind.Utc),
                IdCaja = 1,
                IdUsuario = 1
            });

        await context.SaveChangesAsync();
        return context;
    }

    [Fact]
    public async Task GetSaldoAsync_ConLimite_CalculaSaldoYDisponible()
    {
        await using var context = await SeedAsync();

        var result = await CreateService(context).GetSaldoAsync(2, NegocioId);

        Assert.Equal(2, result.IdCliente);
        Assert.Equal("Juan Pérez", result.NombreCliente);
        Assert.Equal(200m, result.TotalVentasFiado);
        Assert.Equal(150m, result.TotalPagado);
        Assert.Equal(50m, result.SaldoPendiente);
        Assert.Equal(1000m, result.LimiteCredito);
        Assert.Equal(950m, result.CreditoDisponible);
        Assert.True(result.PermiteFiado);
        Assert.Equal(1, result.CantidadVentasPendientes);

        var pendiente = Assert.Single(result.VentasPendientes);
        Assert.Equal(1, pendiente.Id);
        Assert.Equal("Pendiente", pendiente.Estado);
        Assert.Equal(150m, pendiente.TotalPagado);
        Assert.Equal(50m, pendiente.SaldoPendiente);
    }

    [Fact]
    public async Task GetSaldoAsync_SinLimite_CreditoDisponibleEsNull()
    {
        await using var context = await SeedAsync();

        var result = await CreateService(context).GetSaldoAsync(3, NegocioId);

        Assert.Equal(150m, result.TotalVentasFiado);
        Assert.Equal(50m, result.TotalPagado);
        Assert.Equal(100m, result.SaldoPendiente);
        Assert.Null(result.LimiteCredito);
        Assert.Null(result.CreditoDisponible);
        Assert.True(result.PermiteFiado);
        var pendiente = Assert.Single(result.VentasPendientes);
        Assert.Equal(100m, pendiente.SaldoPendiente);
    }

    [Fact]
    public async Task GetSaldoAsync_NoPermiteFiado_CreditoDisponibleEsCero()
    {
        await using var context = await SeedAsync();

        var result = await CreateService(context).GetSaldoAsync(4, NegocioId);

        Assert.Equal(100m, result.TotalVentasFiado);
        Assert.Equal(0m, result.TotalPagado);
        Assert.Equal(100m, result.SaldoPendiente);
        Assert.Null(result.LimiteCredito);
        Assert.Equal(0m, result.CreditoDisponible);
        Assert.False(result.PermiteFiado);
    }

    [Fact]
    public async Task GetSaldoAsync_ClienteInexistente_DevuelveCeros()
    {
        await using var context = await SeedAsync();

        var result = await CreateService(context).GetSaldoAsync(999, NegocioId);

        Assert.Equal(0, result.IdCliente);
        Assert.Equal(0m, result.SaldoPendiente);
        Assert.Null(result.LimiteCredito);
        Assert.Null(result.CreditoDisponible);
        Assert.False(result.PermiteFiado);
        Assert.Empty(result.VentasPendientes);
        Assert.Equal(0, result.CantidadVentasPendientes);
    }

    [Fact]
    public async Task GetVentasAsync_IncluyeTotalPagadoYSaldoPendiente()
    {
        await using var context = await SeedAsync();

        var result = await CreateService(context).GetVentasAsync(2, NegocioId, 1, 20);

        Assert.Equal(3, result.TotalCount);
        var venta1 = result.Items.Single(v => v.Id == 1);
        Assert.Equal(150m, venta1.TotalPagado);
        Assert.Equal(50m, venta1.SaldoPendiente);

        var venta2 = result.Items.Single(v => v.Id == 2);
        Assert.Equal(200m, venta2.TotalPagado);
        Assert.Equal(0m, venta2.SaldoPendiente);

        // Venta anulada: no hay deuda pendiente.
        var venta3 = result.Items.Single(v => v.Id == 3);
        Assert.Equal("Anulada", venta3.Estado);
        Assert.Equal(0m, venta3.TotalPagado);
        Assert.Equal(0m, venta3.SaldoPendiente);
    }

    [Fact]
    public async Task GetPagosAsync_OrdenaPorFechaEfectivaYExponeFechaPagoEIdCaja()
    {
        await using var context = await SeedAsync();

        var result = await CreateService(context).GetPagosAsync(2, NegocioId);

        Assert.Equal(new[] { 2, 1, 3, 4 }, result.Select(p => p.IdPago).ToArray());

        var conFecha = result[0];
        Assert.Equal(new DateTime(2026, 12, 29, 11, 0, 0, DateTimeKind.Utc), conFecha.FechaPago);
        Assert.Equal(2, conFecha.IdCaja);
        Assert.Equal("TransferenciaBancaria", conFecha.MetodoPago);

        var legacy = result.Single(p => p.IdPago == 3);
        Assert.Null(legacy.FechaPago);
        Assert.Null(legacy.IdCaja);
        Assert.Equal(new DateTime(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc), legacy.FechaVenta);

        var otroCliente = result.SingleOrDefault(p => p.IdPago == 5);
        Assert.Null(otroCliente);
    }
}
