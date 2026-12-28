using API.Data;
using API.Models;
using API.Services.Common;
using API.Services.Informes;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace API.Tests.Informes;

/// <summary>
/// Los presets y rangos de informes deben usar el dia calendario de Argentina (UTC-3),
/// no el dia UTC. A las 21:00 de Argentina UTC ya es el dia siguiente.
/// </summary>
public class HorarioArgentinaInformesTests
{
    private sealed class FixedTimeProvider(DateTimeOffset ahoraUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => ahoraUtc;
    }

    private static AppDbContext CrearContexto()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static InformesService CrearServicio(AppDbContext context, DateTimeOffset ahoraUtc)
    {
        var currentUser = new Mock<ICurrentUserService>();
        currentUser.SetupGet(u => u.NegocioId).Returns(1);
        return new InformesService(context, currentUser.Object, new FixedTimeProvider(ahoraUtc));
    }

    private static Venta Venta(int id, DateTime fechaUtc, decimal total) => new()
    {
        Id = id,
        Id_negocio = 1,
        IdUsuario = 1,
        FechaVenta = fechaUtc,
        TotalVenta = total
    };

    [Fact]
    public async Task VentasResumen_Hoy_DespuesDeLas21HorasArgentina_ConservaElDiaLocal()
    {
        await using var context = CrearContexto();
        context.Ventas.AddRange(
            // 2026-12-27 20:30 en Argentina
            Venta(1, new DateTime(2026, 12, 27, 23, 30, 0, DateTimeKind.Utc), 100m),
            // 2026-12-27 22:30 en Argentina (ya es 2026-12-28 en UTC)
            Venta(2, new DateTime(2026, 12, 28, 1, 30, 0, DateTimeKind.Utc), 250m));
        await context.SaveChangesAsync();

        // 2026-12-28 02:30 UTC = 2026-12-27 23:30 en Argentina
        var service = CrearServicio(context, new DateTimeOffset(2026, 12, 28, 2, 30, 0, TimeSpan.Zero));

        var result = await service.GetVentasResumenAsync(null, null, "hoy", CancellationToken.None);

        Assert.Equal(350m, result.TotalVentas);
        Assert.Equal(2, result.CantidadVentas);
        Assert.Equal("2026-12-27 al 2026-12-27", result.Periodo);
    }

    [Fact]
    public async Task IngresosGastos_Hoy_DespuesDeLas21HorasArgentina_ConservaElDiaLocal()
    {
        await using var context = CrearContexto();
        context.Proveedores.Add(new Proveedor { Id = 1, Id_negocio = 1, Nombre = "Proveedor" });
        context.Ventas.AddRange(
            Venta(1, new DateTime(2026, 12, 27, 23, 30, 0, DateTimeKind.Utc), 100m),
            Venta(2, new DateTime(2026, 12, 28, 1, 30, 0, DateTimeKind.Utc), 250m));
        context.Compras.AddRange(
            new Compra
            {
                Id = 1, Id_negocio = 1, IdProveedor = 1, IdUsuario = 1,
                FechaCompra = new DateTime(2026, 12, 27, 23, 45, 0, DateTimeKind.Utc),
                TotalGasto = 40m
            },
            new Compra
            {
                Id = 2, Id_negocio = 1, IdProveedor = 1, IdUsuario = 1,
                FechaCompra = new DateTime(2026, 12, 28, 1, 45, 0, DateTimeKind.Utc),
                TotalGasto = 60m
            });
        await context.SaveChangesAsync();

        var service = CrearServicio(context, new DateTimeOffset(2026, 12, 28, 2, 30, 0, TimeSpan.Zero));

        var result = await service.GetIngresosGastosAsync(null, null, "hoy", CancellationToken.None);

        Assert.Equal(350m, result.VentasTotales);
        Assert.Equal(100m, result.ComprasTotales);
        Assert.Equal(250m, result.FlujoNeto);
    }

    [Fact]
    public async Task VentasResumen_RangoPersonalizado_UsaDiasCalendarioDeArgentina()
    {
        await using var context = CrearContexto();
        context.Ventas.AddRange(
            // 2026-12-26 22:00 en Argentina (fuera del 27)
            Venta(1, new DateTime(2026, 12, 27, 1, 0, 0, DateTimeKind.Utc), 50m),
            // 2026-12-27 20:30 en Argentina
            Venta(2, new DateTime(2026, 12, 27, 23, 30, 0, DateTimeKind.Utc), 100m),
            // 2026-12-27 22:30 en Argentina
            Venta(3, new DateTime(2026, 12, 28, 1, 30, 0, DateTimeKind.Utc), 250m),
            // 2026-12-27 23:59:59.999 en Argentina (limite incluido)
            Venta(4, new DateTime(2026, 12, 28, 2, 59, 59, 999, DateTimeKind.Utc), 25m),
            // 2026-12-28 00:00 en Argentina (fuera del 27)
            Venta(5, new DateTime(2026, 12, 28, 3, 0, 0, DateTimeKind.Utc), 75m),
            // 2026-12-28 00:30 en Argentina (fuera del 27)
            Venta(6, new DateTime(2026, 12, 28, 3, 30, 0, DateTimeKind.Utc), 90m));
        await context.SaveChangesAsync();

        var service = CrearServicio(context, new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));

        var result = await service.GetVentasResumenAsync(
            new DateTime(2026, 12, 27), new DateTime(2026, 12, 27), null, CancellationToken.None);

        Assert.Equal(375m, result.TotalVentas);
        Assert.Equal(3, result.CantidadVentas);
        Assert.Equal("2026-12-27 al 2026-12-27", result.Periodo);
    }

    [Fact]
    public async Task VentasResumen_Semana_EmpiezaElLunesEnArgentina()
    {
        await using var context = CrearContexto();
        context.Ventas.AddRange(
            // Domingo 2026-12-27 23:30 en Argentina (semana anterior)
            Venta(1, new DateTime(2026, 12, 28, 2, 30, 0, DateTimeKind.Utc), 80m),
            // Lunes 2026-12-28 00:30 en Argentina (semana actual)
            Venta(2, new DateTime(2026, 12, 28, 3, 30, 0, DateTimeKind.Utc), 120m));
        await context.SaveChangesAsync();

        // Lunes 2026-12-28 01:00 en Argentina
        var service = CrearServicio(context, new DateTimeOffset(2026, 12, 28, 4, 0, 0, TimeSpan.Zero));

        var result = await service.GetVentasResumenAsync(null, null, "semana", CancellationToken.None);

        Assert.Equal(120m, result.TotalVentas);
        Assert.Equal(1, result.CantidadVentas);
        Assert.Equal("2026-12-28 al 2026-12-28", result.Periodo);
    }

    [Fact]
    public async Task VentasResumen_Mes_EmpiezaElPrimerDiaEnArgentina()
    {
        await using var context = CrearContexto();
        context.Ventas.AddRange(
            // 2026-11-30 23:30 en Argentina (mes anterior)
            Venta(1, new DateTime(2026, 12, 1, 2, 30, 0, DateTimeKind.Utc), 80m),
            // 2026-12-01 00:30 en Argentina (mes actual)
            Venta(2, new DateTime(2026, 12, 1, 3, 30, 0, DateTimeKind.Utc), 120m));
        await context.SaveChangesAsync();

        // 2026-12-01 01:00 en Argentina
        var service = CrearServicio(context, new DateTimeOffset(2026, 12, 1, 4, 0, 0, TimeSpan.Zero));

        var result = await service.GetVentasResumenAsync(null, null, "mes", CancellationToken.None);

        Assert.Equal(120m, result.TotalVentas);
        Assert.Equal(1, result.CantidadVentas);
        Assert.Equal("2026-12-01 al 2026-12-01", result.Periodo);
    }
}
