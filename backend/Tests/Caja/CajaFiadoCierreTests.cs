using API.Data;
using API.Models;
using API.Services.Auditoria;
using API.Services.Caja;
using API.Services.Common;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace API.Tests.Caja;

/// <summary>
/// Cierre de caja con fiado (S5): devengado en la caja de la venta (Venta.IdCaja),
/// cobrado en la caja del pago (Pago.IdCaja), con fallback legacy por movimiento.
/// </summary>
public class CajaFiadoCierreTests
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

    private static API.Models.Caja BuildCaja(int id, int negocioId, string estado = "Abierta") => new()
    {
        Id = id,
        Id_negocio = negocioId,
        Id_usuario_apertura = 1,
        FechaApertura = new DateTime(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc),
        MontoInicial = 0m,
        Estado = estado
    };

    private static Producto BuildProducto(int id, int negocioId, decimal compra = 50m) => new()
    {
        Id = id,
        Id_negocio = negocioId,
        Nombre = $"Producto {id}",
        PrecioCompra = compra,
        PrecioVenta = 100m,
        StockActual = 10,
        StockMinimo = 1,
        Activo = true
    };

    [Fact]
    public async Task ObtenerGananciaAsync_CobranzaEnOtraCaja_SeDevengaEnCajaDeLaVenta_YSoloCobraEnCajaDelPago()
    {
        await using var context = CreateContext();
        context.Cajas.AddRange(BuildCaja(1, 1), BuildCaja(2, 1));
        context.Productos.Add(BuildProducto(1, 1));
        context.Ventas.Add(new Venta
        {
            Id = 1,
            Id_negocio = 1,
            IdUsuario = 1,
            IdCaja = 1,
            FechaVenta = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc),
            TotalVenta = 300m
        });
        context.DetallesVenta.Add(new DetalleVenta
        {
            Id = 1,
            IdVenta = 1,
            IdProducto = 1,
            Cantidad = 3,
            PrecioUnitario = 100m
        });
        context.Pagos.AddRange(
            new Pago
            {
                Id = 1,
                IdVenta = 1,
                MetodoPago = Enums.MetodoPago.Efectivo,
                Monto = 100m,
                IdCaja = 1,
                FechaPago = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc)
            },
            new Pago
            {
                Id = 2,
                IdVenta = 1,
                MetodoPago = Enums.MetodoPago.TarjetaDebito,
                Monto = 200m,
                IdCaja = 2,
                FechaPago = new DateTime(2026, 12, 28, 12, 0, 0, DateTimeKind.Utc)
            });
        await context.SaveChangesAsync();

        var service = CreateService(context);
        var caja1 = await service.ObtenerGananciaAsync(1, 1);
        var caja2 = await service.ObtenerGananciaAsync(2, 1);

        Assert.Equal(1, caja1.VentasCantidad);
        Assert.Equal(300m, caja1.TotalVendido);
        Assert.Equal(150m, caja1.Ganancia);
        Assert.Equal(150m, caja1.CostoVendido);
        var pagoCaja1 = Assert.Single(caja1.PagosPorMetodo);
        Assert.Equal("Efectivo", pagoCaja1.MetodoPago);
        Assert.Equal(100m, pagoCaja1.Monto);

        Assert.Equal(0, caja2.VentasCantidad);
        Assert.Equal(0m, caja2.TotalVendido);
        Assert.Equal(0m, caja2.Ganancia);
        Assert.Equal(0m, caja2.CostoVendido);
        var pagoCaja2 = Assert.Single(caja2.PagosPorMetodo);
        Assert.Equal("TarjetaDebito", pagoCaja2.MetodoPago);
        Assert.Equal(200m, pagoCaja2.Monto);
    }

    [Fact]
    public async Task ObtenerGananciaAsync_VentaCienPorCientoFiado_SinPagosNiMovimientos_CuentaEnSuCaja()
    {
        await using var context = CreateContext();
        context.Cajas.Add(BuildCaja(1, 1));
        context.Productos.Add(BuildProducto(1, 1));
        context.Ventas.Add(new Venta
        {
            Id = 1,
            Id_negocio = 1,
            IdUsuario = 1,
            IdCaja = 1,
            FechaVenta = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc),
            TotalVenta = 200m
        });
        context.DetallesVenta.Add(new DetalleVenta
        {
            Id = 1,
            IdVenta = 1,
            IdProducto = 1,
            Cantidad = 2,
            PrecioUnitario = 100m
        });
        await context.SaveChangesAsync();

        var result = await CreateService(context).ObtenerGananciaAsync(1, 1);

        Assert.Equal(1, result.VentasCantidad);
        Assert.Equal(200m, result.TotalVendido);
        Assert.Equal(100m, result.Ganancia);
        Assert.Equal(100m, result.CostoVendido);
        Assert.NotNull(result.PagosPorMetodo);
        Assert.Empty(result.PagosPorMetodo);
    }

    [Fact]
    public async Task ObtenerGananciaAsync_LegacyYFilasNuevas_NoDuplicanVentasNiPagos()
    {
        await using var context = CreateContext();
        context.Cajas.Add(BuildCaja(1, 1));
        context.Productos.Add(BuildProducto(1, 1));

        // Venta legacy: sin IdCaja, vinculada por movimiento "Venta #1", pago legacy sin IdCaja.
        context.Ventas.Add(new Venta
        {
            Id = 1,
            Id_negocio = 1,
            IdUsuario = 1,
            FechaVenta = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc),
            TotalVenta = 100m
        });
        // Venta nueva: IdCaja = 1, pago legacy sin IdCaja (fallback a la caja de la venta).
        context.Ventas.Add(new Venta
        {
            Id = 2,
            Id_negocio = 1,
            IdUsuario = 1,
            IdCaja = 1,
            FechaVenta = new DateTime(2026, 12, 28, 10, 30, 0, DateTimeKind.Utc),
            TotalVenta = 200m
        });
        context.DetallesVenta.AddRange(
            new DetalleVenta { Id = 1, IdVenta = 1, IdProducto = 1, Cantidad = 1, PrecioUnitario = 100m },
            new DetalleVenta { Id = 2, IdVenta = 2, IdProducto = 1, Cantidad = 2, PrecioUnitario = 100m });
        context.Pagos.AddRange(
            new Pago { Id = 1, IdVenta = 1, MetodoPago = Enums.MetodoPago.Efectivo, Monto = 100m },
            new Pago { Id = 2, IdVenta = 2, MetodoPago = Enums.MetodoPago.Efectivo, Monto = 150m });
        context.MovimientosCaja.Add(new MovimientoCaja
        {
            Id = 1,
            Id_caja = 1,
            Id_negocio = 1,
            Tipo = "Ingreso",
            Monto = 100m,
            Descripcion = "Venta #1",
            Fecha = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc),
            Id_usuario = 1
        });
        await context.SaveChangesAsync();

        var result = await CreateService(context).ObtenerGananciaAsync(1, 1);

        Assert.Equal(2, result.VentasCantidad);
        Assert.Equal(300m, result.TotalVendido);
        Assert.Equal(150m, result.Ganancia);
        Assert.Equal(150m, result.CostoVendido);
        var pago = Assert.Single(result.PagosPorMetodo);
        Assert.Equal("Efectivo", pago.MetodoPago);
        Assert.Equal(250m, pago.Monto);
    }

    [Fact]
    public async Task ObtenerGananciaAsync_VentaAnuladaConCobroEnCaja_ExcluyeDevengadoYPago()
    {
        await using var context = CreateContext();
        context.Cajas.Add(BuildCaja(1, 1));
        context.Productos.Add(BuildProducto(1, 1));
        context.Ventas.Add(new Venta
        {
            Id = 1,
            Id_negocio = 1,
            IdUsuario = 1,
            IdCaja = 1,
            FechaVenta = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc),
            TotalVenta = 100m,
            Anulada = true
        });
        context.DetallesVenta.Add(new DetalleVenta
        {
            Id = 1,
            IdVenta = 1,
            IdProducto = 1,
            Cantidad = 1,
            PrecioUnitario = 100m
        });
        context.Pagos.Add(new Pago
        {
            Id = 1,
            IdVenta = 1,
            MetodoPago = Enums.MetodoPago.Efectivo,
            Monto = 100m,
            IdCaja = 1
        });
        await context.SaveChangesAsync();

        var result = await CreateService(context).ObtenerGananciaAsync(1, 1);

        Assert.Equal(0, result.VentasCantidad);
        Assert.Equal(0m, result.TotalVendido);
        Assert.Equal(0m, result.Ganancia);
        Assert.Equal(0m, result.CostoVendido);
        Assert.Empty(result.PagosPorMetodo);
    }

    [Fact]
    public async Task ObtenerGananciaAsync_PagoDeVentaDeOtroNegocio_NoSeCuenta()
    {
        await using var context = CreateContext();
        context.Cajas.Add(BuildCaja(1, 1));
        context.Productos.Add(BuildProducto(2, 2));
        context.Ventas.Add(new Venta
        {
            Id = 10,
            Id_negocio = 2,
            IdUsuario = 2,
            FechaVenta = new DateTime(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc),
            TotalVenta = 100m
        });
        context.DetallesVenta.Add(new DetalleVenta
        {
            Id = 1,
            IdVenta = 10,
            IdProducto = 2,
            Cantidad = 1,
            PrecioUnitario = 100m
        });
        context.Pagos.Add(new Pago
        {
            Id = 1,
            IdVenta = 10,
            MetodoPago = Enums.MetodoPago.TarjetaCredito,
            Monto = 50m,
            IdCaja = 1
        });
        await context.SaveChangesAsync();

        var result = await CreateService(context).ObtenerGananciaAsync(1, 1);

        Assert.Equal(0, result.VentasCantidad);
        Assert.Equal(0m, result.TotalVendido);
        Assert.Equal(0m, result.Ganancia);
        Assert.Equal(0m, result.CostoVendido);
        Assert.Empty(result.PagosPorMetodo);
    }
}
