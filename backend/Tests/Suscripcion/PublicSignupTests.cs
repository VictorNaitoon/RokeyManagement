using System.Net;
using API.Controllers.Tenant;
using API.Data;
using API.DTO.Request;
using API.DTO.Response;
using API.Models;
using API.Options;
using API.RateLimiting;
using API.Services.Auth;
using API.Services.Tenant;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MsOptions = Microsoft.Extensions.Options.Options;
using SuscripcionModel = API.Models.Suscripcion;

namespace API.Tests.Suscripcion;

public class PublicSignupTests
{
    private static AppDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static RegisterTenantRequest RegisterRequest(string email = "nuevo@example.com") => new()
    {
        Email = email,
        Password = "Password1!",
        Nombre = "Ana",
        Apellido = "B",
        NombreNegocio = "Negocio Nuevo",
        CUIT = "20-33333333-3",
        Direccion = "Calle 1",
        Telefono = "123",
        TipoNegocio = "Ferreteria",
        IdPlan = 1,
        TipoFacturacion = "Mensual"
    };

    private static StartTrialRequest TrialRequest(string email = "trial@example.com") => new()
    {
        Email = email,
        Password = "Password1!",
        Nombre = "Ana",
        Apellido = "B",
        NombreNegocio = "Negocio Trial",
        CUIT = "20-22222222-2",
        Direccion = "Calle 1",
        Telefono = "123",
        TipoNegocio = "Ferreteria"
    };

    private static Mock<ITenantService> TenantServiceMock() => new();

    [Fact]
    public async Task PublicSignup_Disabled_RegisterReturns404WithoutCreating()
    {
        using var ctx = NewContext();
        var tenantService = TenantServiceMock();
        var jwt = new Mock<IJwtService>();
        var controller = new TenantController(
            tenantService.Object,
            jwt.Object,
            ctx,
            MsOptions.Create(new PublicSignupOptions { Enabled = false }));

        var result = await controller.RegisterTenant(RegisterRequest());

        var notFound = Assert.IsType<NotFoundObjectResult>(result);
        var error = Assert.IsType<ErrorResponse>(notFound.Value);
        Assert.False(string.IsNullOrWhiteSpace(error.Error));
        tenantService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task PublicSignup_Disabled_TrialReturns404WithoutCreating()
    {
        using var ctx = NewContext();
        var tenantService = TenantServiceMock();
        var jwt = new Mock<IJwtService>();
        var controller = new TenantController(
            tenantService.Object,
            jwt.Object,
            ctx,
            MsOptions.Create(new PublicSignupOptions { Enabled = false }));

        var result = await controller.StartTrial(TrialRequest());

        var notFound = Assert.IsType<NotFoundObjectResult>(result);
        var error = Assert.IsType<ErrorResponse>(notFound.Value);
        Assert.False(string.IsNullOrWhiteSpace(error.Error));
        tenantService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RegisterTenant_WhenEnabled_CallsServiceAndReturnsToken()
    {
        using var ctx = NewContext();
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
        await ctx.SaveChangesAsync();
        var negocio = new Negocio
        {
            Id = 2,
            Nombre = "Negocio Nuevo",
            CUIT = "20-33333333-3",
            Estado = Enums.EstadoNegocio.Activo,
            Tipo = Enums.TipoNegocio.Ferreteria,
            FechaInicioActividades = DateTime.UtcNow
        };
        var usuario = new Usuario
        {
            Id = 3,
            Id_negocio = 2,
            Nombre = "Ana",
            Apellido = "B",
            Email = "nuevo@example.com",
            PasswordHash = "hash",
            Rol = Enums.RolUsuario.Dueño,
            Activo = true
        };
        var suscripcion = new SuscripcionModel
        {
            Id = 4,
            Id_negocio = 2,
            IdPlan = 1,
            FechaInicio = DateTime.UtcNow,
            Estado = Enums.EstadoSuscripcion.PendientePago,
            TipoFacturacion = Enums.TipoFacturacion.Mensual
        };
        var tenantService = TenantServiceMock();
        tenantService
            .Setup(t => t.CreateTenantAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(),
                It.IsAny<string>(), 1, "Mensual"))
            .ReturnsAsync((negocio, usuario, suscripcion, (string?)null));
        var jwt = new Mock<IJwtService>();
        jwt.Setup(j => j.GenerateToken(usuario)).Returns("jwt-token");
        var controller = new TenantController(
            tenantService.Object,
            jwt.Object,
            ctx,
            MsOptions.Create(new PublicSignupOptions { Enabled = true }));

        var result = await controller.RegisterTenant(RegisterRequest());

        var created = Assert.IsType<CreatedAtActionResult>(result);
        var body = Assert.IsType<RegisterTenantResponse>(created.Value);
        Assert.Equal("jwt-token", body.Token);
        Assert.Equal("Básico", body.Plan);
        Assert.Equal(4, body.IdSuscripcion);
    }

    [Fact]
    public async Task StartTrial_CreatesActiveSubscriptionFor14Days()
    {
        using var ctx = NewContext();
        var fechaInicio = DateTime.UtcNow;
        var negocio = new Negocio
        {
            Id = 10,
            Nombre = "Negocio Trial",
            CUIT = "20-22222222-2",
            Estado = Enums.EstadoNegocio.Activo,
            Tipo = Enums.TipoNegocio.Ferreteria,
            FechaInicioActividades = fechaInicio
        };
        var usuario = new Usuario
        {
            Id = 20,
            Id_negocio = 10,
            Nombre = "Ana",
            Apellido = "B",
            Email = "trial@example.com",
            PasswordHash = "hash",
            Rol = Enums.RolUsuario.Dueño,
            Activo = true
        };
        var suscripcion = new SuscripcionModel
        {
            Id = 30,
            Id_negocio = 10,
            IdPlan = 1,
            FechaInicio = fechaInicio,
            FechaProximoPago = fechaInicio.AddMonths(1),
            Estado = Enums.EstadoSuscripcion.PendientePago,
            TipoFacturacion = Enums.TipoFacturacion.Mensual
        };
        ctx.Negocios.Add(negocio);
        ctx.Usuarios.Add(usuario);
        ctx.Suscripciones.Add(suscripcion);
        await ctx.SaveChangesAsync();

        var tenantService = TenantServiceMock();
        tenantService
            .Setup(t => t.CreateTenantAsync(
                "trial@example.com", "Password1!", "Ana", "B", "Negocio Trial", "20-22222222-2",
                "Calle 1", "123", "Ferreteria", 1, "Mensual"))
            .ReturnsAsync((negocio, usuario, suscripcion, (string?)null));
        var jwt = new Mock<IJwtService>();
        jwt.Setup(j => j.GenerateToken(usuario)).Returns("jwt-token");
        var controller = new TenantController(
            tenantService.Object,
            jwt.Object,
            ctx,
            MsOptions.Create(new PublicSignupOptions { Enabled = true }));

        var result = await controller.StartTrial(TrialRequest());

        var created = Assert.IsType<CreatedAtActionResult>(result);
        var body = Assert.IsType<RegisterTenantResponse>(created.Value);
        Assert.Equal("jwt-token", body.Token);
        Assert.Equal("Básico", body.Plan);

        ctx.ChangeTracker.Clear();
        var stored = ctx.Suscripciones.AsNoTracking().Single(s => s.Id == 30);
        Assert.Equal(Enums.EstadoSuscripcion.Activa, stored.Estado);
        Assert.Equal(fechaInicio.AddDays(14), stored.FechaFin);
        Assert.Equal(fechaInicio.AddDays(14), stored.FechaProximoPago);
    }

    [Fact]
    public async Task PublicSignupRateLimiter_Returns429AfterConfiguredPermitLimit()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["PublicSignup:Enabled"] = "true",
            ["PublicSignup:PermitLimit"] = "2",
            ["PublicSignup:WindowSeconds"] = "60"
        });
        builder.Services.AddPublicSignupRateLimiter(builder.Configuration);

        await using var app = builder.Build();
        app.UseRateLimiter();
        app.MapPost("/test-signup", () => Results.Ok())
            .RequireRateLimiting(PublicSignupRateLimiter.PolicyName);

        await app.StartAsync();
        using var client = app.GetTestClient();

        var responses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            var response = await client.PostAsync("/test-signup", content: null);
            responses.Add(response.StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, responses[0]);
        Assert.Equal(HttpStatusCode.OK, responses[1]);
        Assert.Equal(HttpStatusCode.TooManyRequests, responses[2]);

        await app.StopAsync();
    }

    [Fact]
    public void PublicSignupOptions_FromConfiguration_InvalidValuesFallBackToDefaults()
    {
        var invalid = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PublicSignup:Enabled"] = "not-a-bool",
                ["PublicSignup:PermitLimit"] = "not-a-number",
                ["PublicSignup:WindowSeconds"] = "-5"
            })
            .Build();

        var fallback = PublicSignupOptions.FromConfiguration(invalid);
        Assert.False(fallback.Enabled);
        Assert.Equal(5, fallback.PermitLimit);
        Assert.Equal(60, fallback.WindowSeconds);

        var valid = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PublicSignup:Enabled"] = "true",
                ["PublicSignup:PermitLimit"] = "2",
                ["PublicSignup:WindowSeconds"] = "30"
            })
            .Build();

        var parsed = PublicSignupOptions.FromConfiguration(valid);
        Assert.True(parsed.Enabled);
        Assert.Equal(2, parsed.PermitLimit);
        Assert.Equal(30, parsed.WindowSeconds);
    }
}
