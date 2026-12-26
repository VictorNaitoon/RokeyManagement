using API.Data;
using API.DTO.Request.Suscripcion;
using API.Models;
using API.Services.Suscripcion;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SuscripcionModel = API.Models.Suscripcion;

namespace API.Tests.Suscripcion;

public class SubscriptionActivationTests
{
    private static AppDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static SuscripcionService NewService(AppDbContext ctx) =>
        new(ctx,
            new Mock<IMetricaUsoService>().Object,
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<SuscripcionService>.Instance);

    private static async Task SeedPlansAsync(AppDbContext ctx)
    {
        ctx.Planes.Add(new Plan
        {
            Id = 1,
            Nombre = "Básico",
            PrecioMensual = 10m,
            PrecioAnual = 100m,
            MaxUsuarios = 1,
            MaxProductos = 10,
            MaxTransaccionesMes = 10,
            Activo = true,
            Orden = 1
        });
        ctx.Planes.Add(new Plan
        {
            Id = 2,
            Nombre = "Profesional",
            PrecioMensual = 25m,
            PrecioAnual = 250m,
            MaxUsuarios = 5,
            MaxProductos = 100,
            MaxTransaccionesMes = 100,
            Activo = true,
            Orden = 2
        });
        await ctx.SaveChangesAsync();
    }

    private static async Task SeedTenantWithSubscriptionAsync(
        AppDbContext ctx,
        Enums.EstadoSuscripcion estado,
        Enums.EstadoNegocio estadoNegocio = Enums.EstadoNegocio.Activo)
    {
        ctx.Negocios.Add(new Negocio
        {
            Id = 1,
            Nombre = "MVP",
            CUIT = "20-12345678-9",
            Estado = estadoNegocio,
            Tipo = Enums.TipoNegocio.Ferreteria,
            FechaInicioActividades = DateTime.UtcNow.AddMonths(-3)
        });
        ctx.Suscripciones.Add(new SuscripcionModel
        {
            Id = 1,
            Id_negocio = 1,
            IdPlan = 1,
            FechaInicio = DateTime.UtcNow.AddDays(-30),
            FechaFin = DateTime.UtcNow.AddDays(-1),
            FechaProximoPago = DateTime.UtcNow.AddDays(-1),
            Estado = estado,
            TipoFacturacion = Enums.TipoFacturacion.Mensual
        });
        await ctx.SaveChangesAsync();
    }

    private static SuscripcionRequest Request(int idPlan = 2) => new()
    {
        IdPlan = idPlan,
        TipoFacturacion = Enums.TipoFacturacion.Mensual
    };

    [Fact]
    public async Task ClientCreateSuscripcion_WithoutPayment_StaysPendientePago()
    {
        using var ctx = NewContext();
        await SeedPlansAsync(ctx);
        ctx.Negocios.Add(new Negocio
        {
            Id = 1,
            Nombre = "Nuevo",
            CUIT = "20-11111111-1",
            Estado = Enums.EstadoNegocio.Activo,
            Tipo = Enums.TipoNegocio.Ferreteria,
            FechaInicioActividades = DateTime.UtcNow
        });
        await ctx.SaveChangesAsync();
        var service = NewService(ctx);

        var result = await service.CreateSuscripcionAsync(1, Request(idPlan: 1));

        Assert.Equal(Enums.EstadoSuscripcion.PendientePago, result.Estado);
        ctx.ChangeTracker.Clear();
        Assert.Equal(Enums.EstadoSuscripcion.PendientePago, ctx.Suscripciones.Single(s => s.Id_negocio == 1).Estado);
    }

    [Fact]
    public async Task ClientUpdateSuscripcion_OnPendientePago_ThrowsAndDoesNotActivate()
    {
        using var ctx = NewContext();
        await SeedPlansAsync(ctx);
        await SeedTenantWithSubscriptionAsync(ctx, Enums.EstadoSuscripcion.PendientePago, Enums.EstadoNegocio.Inactivo);
        var service = NewService(ctx);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateSuscripcionAsync(1, Request()));

        ctx.ChangeTracker.Clear();
        var stored = ctx.Suscripciones.Single(s => s.Id == 1);
        Assert.Equal(Enums.EstadoSuscripcion.PendientePago, stored.Estado);
        Assert.Equal(1, stored.IdPlan);
        Assert.Empty(ctx.PagosSuscripcion);
        Assert.Equal(Enums.EstadoNegocio.Inactivo, ctx.Negocios.Single(n => n.Id == 1).Estado);
    }

    [Fact]
    public async Task ClientUpdateSuscripcion_OnVencida_ThrowsAndDoesNotReactivate()
    {
        using var ctx = NewContext();
        await SeedPlansAsync(ctx);
        await SeedTenantWithSubscriptionAsync(ctx, Enums.EstadoSuscripcion.Vencida, Enums.EstadoNegocio.Inactivo);
        var service = NewService(ctx);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateSuscripcionAsync(1, Request()));

        ctx.ChangeTracker.Clear();
        var stored = ctx.Suscripciones.Single(s => s.Id == 1);
        Assert.Equal(Enums.EstadoSuscripcion.Vencida, stored.Estado);
        Assert.Equal(1, stored.IdPlan);
        Assert.Empty(ctx.PagosSuscripcion);
        Assert.Equal(Enums.EstadoNegocio.Inactivo, ctx.Negocios.Single(n => n.Id == 1).Estado);
    }

    [Theory]
    [InlineData(Enums.EstadoSuscripcion.Suspendida)]
    [InlineData(Enums.EstadoSuscripcion.Cancelada)]
    public async Task ClientUpdateSuscripcion_OnOtherNonActivaState_ThrowsWithoutSideEffects(Enums.EstadoSuscripcion estado)
    {
        using var ctx = NewContext();
        await SeedPlansAsync(ctx);
        await SeedTenantWithSubscriptionAsync(ctx, estado, Enums.EstadoNegocio.Inactivo);
        var service = NewService(ctx);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateSuscripcionAsync(1, Request()));

        ctx.ChangeTracker.Clear();
        var stored = ctx.Suscripciones.Single(s => s.Id == 1);
        Assert.Equal(estado, stored.Estado);
        Assert.Equal(1, stored.IdPlan);
        Assert.Empty(ctx.PagosSuscripcion);
        Assert.Equal(Enums.EstadoNegocio.Inactivo, ctx.Negocios.Single(n => n.Id == 1).Estado);
    }

    [Fact]
    public async Task ClientUpdateSuscripcion_OnActiva_CanStillChangePlan()
    {
        using var ctx = NewContext();
        await SeedPlansAsync(ctx);
        await SeedTenantWithSubscriptionAsync(ctx, Enums.EstadoSuscripcion.Activa);
        var service = NewService(ctx);

        var result = await service.UpdateSuscripcionAsync(1, Request());

        Assert.Equal(Enums.EstadoSuscripcion.Activa, result.Estado);
        Assert.Equal(2, result.IdPlan);
        ctx.ChangeTracker.Clear();
        Assert.Equal(2, ctx.Suscripciones.Single(s => s.Id == 1).IdPlan);
        Assert.Equal(Enums.EstadoSuscripcion.Activa, ctx.Suscripciones.Single(s => s.Id == 1).Estado);
    }

    [Fact]
    public async Task SuperAdminCreateSuscripcion_WithActivation_ReturnsActiva()
    {
        using var ctx = NewContext();
        await SeedPlansAsync(ctx);
        ctx.Negocios.Add(new Negocio
        {
            Id = 1,
            Nombre = "Nuevo",
            CUIT = "20-44444444-4",
            Estado = Enums.EstadoNegocio.Activo,
            Tipo = Enums.TipoNegocio.Ferreteria,
            FechaInicioActividades = DateTime.UtcNow
        });
        await ctx.SaveChangesAsync();
        var service = NewService(ctx);

        var result = await service.CreateSuscripcionAsync(1, Request(idPlan: 1), permitirActivacion: true);

        Assert.Equal(Enums.EstadoSuscripcion.Activa, result.Estado);
        ctx.ChangeTracker.Clear();
        Assert.Equal(Enums.EstadoSuscripcion.Activa, ctx.Suscripciones.Single(s => s.Id_negocio == 1).Estado);
    }

    [Fact]
    public async Task SuperAdminUpdateSuscripcion_OnPendientePago_Activates()
    {
        using var ctx = NewContext();
        await SeedPlansAsync(ctx);
        await SeedTenantWithSubscriptionAsync(ctx, Enums.EstadoSuscripcion.PendientePago);
        var service = NewService(ctx);

        var result = await service.UpdateSuscripcionAsync(1, Request(), permitirActivacion: true);

        Assert.Equal(Enums.EstadoSuscripcion.Activa, result.Estado);
        ctx.ChangeTracker.Clear();
        Assert.Equal(Enums.EstadoSuscripcion.Activa, ctx.Suscripciones.Single(s => s.Id == 1).Estado);
        Assert.Equal(2, ctx.Suscripciones.Single(s => s.Id == 1).IdPlan);
    }

    [Fact]
    public async Task SuperAdminUpdateSuscripcion_OnVencida_ReactivatesNegocioAndWritesAuditPayment()
    {
        using var ctx = NewContext();
        await SeedPlansAsync(ctx);
        await SeedTenantWithSubscriptionAsync(ctx, Enums.EstadoSuscripcion.Vencida, Enums.EstadoNegocio.Inactivo);
        var service = NewService(ctx);

        var result = await service.UpdateSuscripcionAsync(1, Request(), permitirActivacion: true);

        Assert.Equal(Enums.EstadoSuscripcion.Activa, result.Estado);
        Assert.Equal(2, result.IdPlan);
        ctx.ChangeTracker.Clear();
        var stored = ctx.Suscripciones.Single(s => s.Id == 1);
        Assert.Equal(Enums.EstadoSuscripcion.Activa, stored.Estado);
        Assert.Equal(Enums.EstadoNegocio.Activo, ctx.Negocios.Single(n => n.Id == 1).Estado);
        Assert.Equal(stored.FechaFin, stored.FechaProximoPago);
        Assert.True(stored.FechaFin > DateTime.UtcNow.AddMonths(1).AddDays(-1));
        var pago = ctx.PagosSuscripcion.Single();
        Assert.Equal(stored.Id, pago.IdSuscripcion);
        Assert.Equal(25m, pago.Monto);
    }
}
