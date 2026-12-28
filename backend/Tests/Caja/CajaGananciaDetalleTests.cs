using API.Data;
using API.Models;
using API.Services.Auditoria;
using API.Services.Caja;
using API.Services.Common;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace API.Tests.Caja;

/// <summary>
/// Ganancia de caja: mantiene el cálculo actual y expone, además,
/// total vendido, costo de lo vendido y lo cobrado por medio de pago.
/// </summary>
public class CajaGananciaDetalleTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static CajaService CreateService(AppDbContext context)
    {
        return new CajaService(
            context,
            Mock.Of<ICurrentUserService>(),
            Mock.Of<IAuditoriaService>());
    }

    private static API.Models.Caja BuildCaja(int id, int negocioId) => new()
    {
        Id = id,
        Id_negocio = negocioId,
        Id_usuario_apertura = 1,
        FechaApertura = new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc),
        MontoInicial = 0m,
        Estado = "Abierta"
    };

    private static MovimientoCaja BuildMovimiento(int id, int cajaId, int negocioId, string tipo, decimal monto, string descripcion) => new()
    {
        Id = id,
        Id_caja = cajaId,
        Id_negocio = negocioId,
        Tipo = tipo,
        Monto = monto,
        Descripcion = descripcion,
        Fecha = new DateTime(2026, 12, 28, 11, 0, 0, DateTimeKind.Utc),
        Id_usuario = 1
    };

    [Fact]
    public async Task ObtenerGananciaAsync_ShouldExposeTotalsAndPaymentBreakdown_WithoutChangingProfit()
    {
        await using var context = CreateContext();
        context.Cajas.Add(BuildCaja(1, 1));
        context.Productos.AddRange(
            new Producto
            {
                Id = 1,
                Id_negocio = 1,
                Nombre = "Cerradura",
                PrecioCompra = 100m,
                PrecioVenta = 200m,
                StockActual = 10,
                StockMinimo = 1,
                Activo = true
            },
            new Producto
            {
                Id = 2,
                Id_negocio = 1,
                Nombre = "Llave",
                PrecioCompra = 50m,
                PrecioVenta = 80m,
                StockActual = 10,
                StockMinimo = 1,
                Activo = true
            });
        context.Ventas.AddRange(
            new Venta
            {
                Id = 1,
                Id_negocio = 1,
                IdUsuario = 1,
                FechaVenta = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc),
                TotalVenta = 400m
            },
            new Venta
            {
                Id = 2,
                Id_negocio = 1,
                IdUsuario = 1,
                FechaVenta = new DateTime(2026, 12, 28, 10, 30, 0, DateTimeKind.Utc),
                TotalVenta = 80m
            });
        context.DetallesVenta.AddRange(
            new DetalleVenta { Id = 1, IdVenta = 1, IdProducto = 1, Cantidad = 2, PrecioUnitario = 200m },
            new DetalleVenta { Id = 2, IdVenta = 2, IdProducto = 2, Cantidad = 1, PrecioUnitario = 80m });
        context.Pagos.AddRange(
            new Pago { Id = 1, IdVenta = 1, MetodoPago = Enums.MetodoPago.Efectivo, Monto = 150m },
            new Pago { Id = 2, IdVenta = 1, MetodoPago = Enums.MetodoPago.TarjetaCredito, Monto = 250m },
            new Pago { Id = 3, IdVenta = 2, MetodoPago = Enums.MetodoPago.Efectivo, Monto = 80m });
        context.MovimientosCaja.AddRange(
            BuildMovimiento(1, 1, 1, "Ingreso", 400m, "Venta #1"),
            BuildMovimiento(2, 1, 1, "Ingreso", 80m, "Venta #2"));
        await context.SaveChangesAsync();

        var result = await CreateService(context).ObtenerGananciaAsync(1, 1);

        // Ganancia queda igual que hoy: (200 - 100) * 2 + (80 - 50) * 1 = 230.
        Assert.Equal(230m, result.Ganancia);
        Assert.Equal(2, result.VentasCantidad);

        // Total vendido, costo de lo vendido y cobrado por medio de pago.
        Assert.Equal(480m, result.TotalVendido);
        Assert.Equal(250m, result.CostoVendido);

        var pagos = result.PagosPorMetodo.ToDictionary(p => p.MetodoPago, p => p.Monto);
        Assert.Equal(2, pagos.Count);
        Assert.Equal(230m, pagos["Efectivo"]);
        Assert.Equal(250m, pagos["TarjetaCredito"]);

        // Orden estable: mayor monto primero.
        Assert.Equal(new[] { 250m, 230m }, result.PagosPorMetodo.Select(p => p.Monto).ToArray());
    }

    [Fact]
    public async Task ObtenerGananciaAsync_ShouldExcludeVoidedSalesFromAllTotalsAndPayments()
    {
        await using var context = CreateContext();
        context.Cajas.Add(BuildCaja(1, 1));
        context.Productos.Add(new Producto
        {
            Id = 1,
            Id_negocio = 1,
            Nombre = "Cerradura",
            PrecioCompra = 100m,
            PrecioVenta = 200m,
            StockActual = 10,
            StockMinimo = 1,
            Activo = true
        });
        context.Ventas.AddRange(
            new Venta
            {
                Id = 1,
                Id_negocio = 1,
                IdUsuario = 1,
                FechaVenta = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc),
                TotalVenta = 200m
            },
            new Venta
            {
                Id = 2,
                Id_negocio = 1,
                IdUsuario = 1,
                FechaVenta = new DateTime(2026, 12, 28, 10, 15, 0, DateTimeKind.Utc),
                TotalVenta = 900m,
                Anulada = true
            });
        context.DetallesVenta.AddRange(
            new DetalleVenta { Id = 1, IdVenta = 1, IdProducto = 1, Cantidad = 1, PrecioUnitario = 200m },
            new DetalleVenta { Id = 2, IdVenta = 2, IdProducto = 1, Cantidad = 3, PrecioUnitario = 300m });
        context.Pagos.AddRange(
            new Pago { Id = 1, IdVenta = 1, MetodoPago = Enums.MetodoPago.Efectivo, Monto = 200m },
            new Pago { Id = 2, IdVenta = 2, MetodoPago = Enums.MetodoPago.TarjetaDebito, Monto = 900m });
        context.MovimientosCaja.AddRange(
            BuildMovimiento(1, 1, 1, "Ingreso", 200m, "Venta #1"),
            BuildMovimiento(2, 1, 1, "Ingreso", 900m, "Venta #2"),
            BuildMovimiento(3, 1, 1, "Egreso", 900m, "Anulación de Venta #2"));
        await context.SaveChangesAsync();

        var result = await CreateService(context).ObtenerGananciaAsync(1, 1);

        Assert.Equal(100m, result.Ganancia);
        Assert.Equal(1, result.VentasCantidad);
        Assert.Equal(200m, result.TotalVendido);
        Assert.Equal(100m, result.CostoVendido);

        var pago = Assert.Single(result.PagosPorMetodo);
        Assert.Equal("Efectivo", pago.MetodoPago);
        Assert.Equal(200m, pago.Monto);
    }

    [Fact]
    public async Task ObtenerGananciaAsync_ShouldExcludeSalesFromOtherTenants_AndRejectForeignCaja()
    {
        await using var context = CreateContext();
        context.Cajas.Add(BuildCaja(1, 1));
        context.Productos.AddRange(
            new Producto
            {
                Id = 1,
                Id_negocio = 1,
                Nombre = "Cerradura propia",
                PrecioCompra = 100m,
                PrecioVenta = 200m,
                StockActual = 10,
                StockMinimo = 1,
                Activo = true
            },
            new Producto
            {
                Id = 2,
                Id_negocio = 2,
                Nombre = "Cerradura ajena",
                PrecioCompra = 50m,
                PrecioVenta = 100m,
                StockActual = 10,
                StockMinimo = 1,
                Activo = true
            });
        context.Ventas.AddRange(
            new Venta
            {
                Id = 1,
                Id_negocio = 1,
                IdUsuario = 1,
                FechaVenta = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc),
                TotalVenta = 200m
            },
            new Venta
            {
                Id = 2,
                Id_negocio = 2,
                IdUsuario = 2,
                FechaVenta = new DateTime(2026, 12, 28, 10, 5, 0, DateTimeKind.Utc),
                TotalVenta = 500m
            });
        context.DetallesVenta.AddRange(
            new DetalleVenta { Id = 1, IdVenta = 1, IdProducto = 1, Cantidad = 1, PrecioUnitario = 200m },
            new DetalleVenta { Id = 2, IdVenta = 2, IdProducto = 2, Cantidad = 5, PrecioUnitario = 100m });
        context.Pagos.AddRange(
            new Pago { Id = 1, IdVenta = 1, MetodoPago = Enums.MetodoPago.Efectivo, Monto = 200m },
            new Pago { Id = 2, IdVenta = 2, MetodoPago = Enums.MetodoPago.TransferenciaBancaria, Monto = 500m });
        context.MovimientosCaja.AddRange(
            BuildMovimiento(1, 1, 1, "Ingreso", 200m, "Venta #1"),
            BuildMovimiento(2, 1, 1, "Ingreso", 500m, "Venta #2"));
        await context.SaveChangesAsync();

        var service = CreateService(context);
        var result = await service.ObtenerGananciaAsync(1, 1);

        Assert.Equal(100m, result.Ganancia);
        Assert.Equal(1, result.VentasCantidad);
        Assert.Equal(200m, result.TotalVendido);
        Assert.Equal(100m, result.CostoVendido);
        var pago = Assert.Single(result.PagosPorMetodo);
        Assert.Equal("Efectivo", pago.MetodoPago);
        Assert.Equal(200m, pago.Monto);

        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.ObtenerGananciaAsync(1, 2));
    }

    [Fact]
    public async Task ObtenerGananciaAsync_ShouldReturnZerosAndEmptyPaymentList_WhenNoActiveSales()
    {
        await using var context = CreateContext();
        context.Cajas.Add(BuildCaja(1, 1));
        context.MovimientosCaja.Add(BuildMovimiento(1, 1, 1, "Ingreso", 1000m, "Aporte manual"));
        await context.SaveChangesAsync();

        var result = await CreateService(context).ObtenerGananciaAsync(1, 1);

        Assert.Equal(0m, result.Ganancia);
        Assert.Equal(0, result.VentasCantidad);
        Assert.Equal(0m, result.TotalVendido);
        Assert.Equal(0m, result.CostoVendido);
        Assert.NotNull(result.PagosPorMetodo);
        Assert.Empty(result.PagosPorMetodo);
    }
}
