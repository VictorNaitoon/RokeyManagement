using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using API.Controllers.SuperAdmin;
using API.Controllers.Suscripcion;
using API.Controllers.Tenant;
using API.Data;
using API.DTO.Request;
using API.DTO.Request.Suscripcion;
using API.DTO.Response;
using API.DTO.Response.Suscripcion;
using API.DTO.Response.Tenant;
using API.Middleware;
using API.Models;
using API.Options;
using API.RateLimiting;
using API.Services.Common;
using API.Services.SuperAdmin;
using API.Services.Tenant;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using Moq;
using JwtNS = API.Services.Auth;
using SubNS = API.Services.Suscripcion;
using SuscripcionModel = API.Models.Suscripcion;

namespace API.Tests.Suscripcion;

public class VerifierHardeningRegressionTests
{
    private const string TestKey = "kkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkkk";
    private static readonly DateTime Start = new(2026, 1, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private sealed class FixedUser : ICurrentUserService
    {
        public int UserId => 1;
        public int NegocioId { get; init; }
        public string Rol { get; init; } = "Dueño";
    }

    private static AppDbContext NewCtx() => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase("vh-" + Guid.NewGuid().ToString("N")).Options);

    private static string ApiDir()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var d = new DirectoryInfo(start);
            while (d != null)
            {
                var a = Path.Combine(d.FullName, "Management", "backend", "API");
                if (File.Exists(Path.Combine(a, "API.csproj"))) return a;
                var b = Path.Combine(d.FullName, "API");
                if (File.Exists(Path.Combine(b, "API.csproj"))) return b;
                d = d.Parent;
            }
        }
        throw new DirectoryNotFoundException("API project directory not found");
    }

    private static async Task SeedPlansAsync(AppDbContext ctx)
    {
        ctx.Planes.Add(new Plan { Id = 1, Nombre = "Básico", Descripcion = "Base", PrecioMensual = 10m, PrecioAnual = 100m, Activo = true, Orden = 1 });
        ctx.Planes.Add(new Plan { Id = 2, Nombre = "Profesional", Descripcion = "Pro", PrecioMensual = 25m, PrecioAnual = 250m, Activo = true, Orden = 2 });
        await ctx.SaveChangesAsync();
    }

    private static async Task SeedTenantAsync(AppDbContext ctx, Enums.EstadoSuscripcion estado,
        Enums.EstadoNegocio negocioEstado = Enums.EstadoNegocio.Inactivo)
    {
        ctx.Negocios.Add(new Negocio
        {
            Id = 1, Nombre = "Tenant", CUIT = "20-12345678-9", Estado = negocioEstado,
            Tipo = Enums.TipoNegocio.Ferreteria, FechaInicioActividades = Start
        });
        ctx.Suscripciones.Add(new SuscripcionModel
        {
            Id = 1, Id_negocio = 1, IdPlan = 1, FechaInicio = Start,
            FechaFin = Start.AddMonths(1), FechaProximoPago = Start.AddMonths(1),
            Estado = estado, TipoFacturacion = Enums.TipoFacturacion.Mensual
        });
        await ctx.SaveChangesAsync();
    }

    private static SuscripcionRequest SubReq(int idPlan = 2, Enums.TipoFacturacion tipo = Enums.TipoFacturacion.Mensual) =>
        new() { IdPlan = idPlan, TipoFacturacion = tipo };

    private static SubNS.SuscripcionService NewSubService(AppDbContext ctx, IMemoryCache? cache = null) =>
        new(ctx, new Mock<SubNS.IMetricaUsoService>().Object,
            cache ?? new MemoryCache(new MemoryCacheOptions()),
            NullLogger<SubNS.SuscripcionService>.Instance);

    private static string StateHash(AppDbContext ctx)
    {
        ctx.ChangeTracker.Clear();
        var payload = new
        {
            subs = ctx.Suscripciones.AsNoTracking().OrderBy(s => s.Id).Select(s => new { s.Id, s.Id_negocio, s.IdPlan, s.FechaInicio, s.FechaFin, s.FechaProximoPago, s.FechaCancelacion, s.MotivoCancelacion, s.Estado, s.TipoFacturacion }).ToList(),
            negs = ctx.Negocios.AsNoTracking().OrderBy(n => n.Id).Select(n => new { n.Id, n.Nombre, n.Estado }).ToList(),
            pagos = ctx.PagosSuscripcion.AsNoTracking().OrderBy(p => p.Id).Select(p => new { p.Id, p.IdSuscripcion, p.Monto, p.FechaPago, p.Metodo, p.Estado }).ToList()
        };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload))));
    }

    private static JwtNS.JwtService JwtSvc() => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Jwt:Key"] = TestKey, ["Jwt:Issuer"] = "RoKeyAPI", ["Jwt:Audience"] = "RoKeyApp"
    }).Build());

    private static TokenValidationParameters Tvp() => new()
    {
        ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true,
        ValidIssuer = "RoKeyAPI", ValidAudience = "RoKeyApp",
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestKey)),
        RoleClaimType = "rol", NameClaimType = "email"
    };

    private static StringContent Json(object value) =>
        new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    private static Dictionary<string, string?> SignupCfg(bool enabled, int? limit = null, int? window = null)
    {
        var d = new Dictionary<string, string?> { ["PublicSignup:Enabled"] = enabled ? "true" : "false" };
        if (limit.HasValue) d["PublicSignup:PermitLimit"] = limit.Value.ToString();
        if (window.HasValue) d["PublicSignup:WindowSeconds"] = window.Value.ToString();
        return d;
    }

    private static RegisterTenantRequest RegisterReq(string email = "nuevo@example.com") => new()
    {
        Email = email, Password = "Password1!", Nombre = "Ana", Apellido = "B",
        NombreNegocio = "Negocio Nuevo", CUIT = "20-33333333-3", Direccion = "Calle 1",
        Telefono = "123", TipoNegocio = "Ferreteria", IdPlan = 1, TipoFacturacion = "Mensual"
    };

    private static StartTrialRequest TrialReq(string email = "trial@example.com") => new()
    {
        Email = email, Password = "Password1!", Nombre = "Ana", Apellido = "B",
        NombreNegocio = "Negocio Trial", CUIT = "20-22222222-2", Direccion = "Calle 1",
        Telefono = "123", TipoNegocio = "Ferreteria"
    };

    private static async Task<WebApplication> StartTenantAppAsync(
        Dictionary<string, string?> configValues, ITenantService tenantService,
        AppDbContext ctx, JwtNS.IJwtService jwt, bool ipHeader = false)
    {
        var values = new Dictionary<string, string?>(configValues)
        {
            ["Jwt:Key"] = TestKey, ["Jwt:Issuer"] = "RoKeyAPI", ["Jwt:Audience"] = "RoKeyApp"
        };
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(values);
        builder.Services.AddSingleton(tenantService);
        builder.Services.AddSingleton(ctx);
        builder.Services.AddSingleton(jwt);
        builder.Services.AddSingleton(new Mock<SubNS.IAuthService>().Object);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o => o.TokenValidationParameters = Tvp());
        builder.Services.AddAuthorization();
        builder.Services.AddControllers().AddApplicationPart(typeof(TenantController).Assembly);
        builder.Services.Configure<PublicSignupOptions>(builder.Configuration.GetSection(PublicSignupOptions.SectionName));
        builder.Services.AddPublicSignupRateLimiter(builder.Configuration);
        builder.Services.AddMemoryCache();
        var app = builder.Build();
        if (ipHeader)
        {
            app.Use(async (c, next) =>
            {
                if (c.Request.Headers.TryGetValue("X-Test-Ip", out var ip))
                    c.Connection.RemoteIpAddress = IPAddress.Parse(ip.ToString());
                await next();
            });
        }
        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseSubscriptionBlocking();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task S1_BusinessMutationEndpoints_RequireDuenoRole_AndGetOnlyMiddlewareBypass()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = TestKey, ["Jwt:Issuer"] = "RoKeyAPI", ["Jwt:Audience"] = "RoKeyApp"
        });
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o => o.TokenValidationParameters = Tvp());
        builder.Services.AddAuthorization();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
        var sub = new Mock<SubNS.ISuscripcionService>();
        sub.Setup(s => s.CreateSuscripcionAsync(3, It.IsAny<SuscripcionRequest>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SuscripcionResponse { Id = 11, Estado = Enums.EstadoSuscripcion.PendientePago });
        sub.Setup(s => s.UpdateSuscripcionAsync(3, It.IsAny<SuscripcionRequest>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SuscripcionResponse { Id = 11, Estado = Enums.EstadoSuscripcion.Activa });
        sub.Setup(s => s.CancelarSuscripcionAsync(3, It.IsAny<CancelarSuscripcionRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SuscripcionResponse { Id = 11, Estado = Enums.EstadoSuscripcion.Cancelada });
        builder.Services.AddSingleton(sub.Object);
        builder.Services.AddSingleton(new Mock<SubNS.IMetricaUsoService>().Object);
        builder.Services.AddControllers().AddApplicationPart(typeof(SuscripcionController).Assembly);
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var client = app.GetTestClient();

        var jwt = JwtSvc();
        var dueno = jwt.GenerateToken(new Usuario { Id = 7, Id_negocio = 3, Email = "d@x.com", Rol = Enums.RolUsuario.Dueño });
        var gerente = jwt.GenerateToken(new Usuario { Id = 8, Id_negocio = 3, Email = "g@x.com", Rol = Enums.RolUsuario.Gerente });
        var empleado = jwt.GenerateToken(new Usuario { Id = 9, Id_negocio = 3, Email = "e@x.com", Rol = Enums.RolUsuario.Empleado });
        var super = jwt.GenerateSuperAdminToken(new SuperAdmin { Id = 1, Email = "sa@x.com", Rol = "SuperAdmin" });
        var body = JsonSerializer.Serialize(SubReq(1));
        var cancel = JsonSerializer.Serialize(new CancelarSuscripcionRequest { MotivoCancelacion = "x" });

        HttpRequestMessage Make(HttpMethod m, string url, string? token, string? json = null)
        {
            var req = new HttpRequestMessage(m, url);
            if (token != null) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            if (json != null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            return req;
        }

        foreach (var (method, url, payload) in new (HttpMethod, string, string?)[]
        {
            (HttpMethod.Post, "/api/v1/suscripcion", body),
            (HttpMethod.Put, "/api/v1/suscripcion", body),
            (HttpMethod.Post, "/api/v1/suscripcion/cancel", cancel)
        })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Make(method, url, null, payload))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Make(method, url, gerente, payload))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Make(method, url, empleado, payload))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Make(method, url, super, payload))).StatusCode);
        }

        var created = await client.SendAsync(Make(HttpMethod.Post, "/api/v1/suscripcion", dueno, body));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var createdBody = JsonSerializer.Deserialize<SuscripcionResponse>(await created.Content.ReadAsStringAsync(), JsonOpts);
        Assert.Equal(Enums.EstadoSuscripcion.PendientePago, createdBody!.Estado);
        sub.Verify(s => s.CreateSuscripcionAsync(3, It.IsAny<SuscripcionRequest>(), false, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Make(HttpMethod.Put, "/api/v1/suscripcion", dueno, body))).StatusCode);
        sub.Verify(s => s.UpdateSuscripcionAsync(3, It.IsAny<SuscripcionRequest>(), false, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Make(HttpMethod.Post, "/api/v1/suscripcion/cancel", dueno, cancel))).StatusCode);
        sub.Verify(s => s.CancelarSuscripcionAsync(3, It.IsAny<CancelarSuscripcionRequest>(), It.IsAny<CancellationToken>()), Times.Once);

        // Middleware: only GET /api/v1/suscripcion* bypasses; all other authenticated paths blocked when subscription cannot operate.
        foreach (var (method, path, blocked) in new (string, string, bool)[]
        {
            ("POST", "/api/v1/suscripcion", true), ("PUT", "/api/v1/suscripcion", true),
            ("DELETE", "/api/v1/suscripcion", true), ("PATCH", "/api/v1/suscripcion", true),
            ("HEAD", "/api/v1/suscripcion", true), ("POST", "/api/v1/suscripcion/cancel", true),
            ("GET", "/api/v1/productos", true), ("GET", "/api/v1/suscripcion", false),
            ("GET", "/api/v1/suscripcion/limites", false), ("GET", "/api/v1/suscripcion/uso", false),
            ("GET", "/API/V1/SUSCRIPCION", false), ("GET", "/api/v1/suscripcion?x=1", false)
        })
        {
            var called = false;
            var mw = new SubscriptionBlockingMiddleware(_ => { called = true; return Task.CompletedTask; },
                NullLogger<SubscriptionBlockingMiddleware>.Instance);
            var ctx = new DefaultHttpContext();
            ctx.Request.Method = method;
            var q = path.IndexOf('?');
            ctx.Request.Path = new PathString(q >= 0 ? path[..q] : path);
            if (q >= 0) ctx.Request.QueryString = new QueryString(path[q..]);
            ctx.Response.Body = new MemoryStream();
            ctx.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("rol", "Dueño"), new Claim("negocioId", "1") }, "T"));
            var auth = new Mock<SubNS.IAuthService>();
            auth.Setup(a => a.CanNegocioOperarAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(false);
            auth.Setup(a => a.GetMensajeBloqueoAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync("blocked");
            await mw.InvokeAsync(ctx, new MemoryCache(new MemoryCacheOptions()), auth.Object);
            if (blocked)
            {
                Assert.False(called, $"{method} {path} must be blocked");
                Assert.Equal(StatusCodes.Status403Forbidden, ctx.Response.StatusCode);
            }
            else
            {
                Assert.True(called, $"{method} {path} must bypass");
                auth.Verify(a => a.CanNegocioOperarAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
            }
        }
        await app.StopAsync();
    }

    [Fact]
    public async Task S2_ClientCreate_DefaultAndExplicitFalse_LeavePendientePago_InvalidInputsNoMutation()
    {
        foreach (var explicitFalse in new[] { false, true })
        {
            using var ctx = NewCtx();
            await SeedPlansAsync(ctx);
            ctx.Negocios.Add(new Negocio { Id = 1, Nombre = "N", CUIT = "20-12345678-9", Estado = Enums.EstadoNegocio.Inactivo, Tipo = Enums.TipoNegocio.Ferreteria, FechaInicioActividades = Start });
            await ctx.SaveChangesAsync();
            var svc = NewSubService(ctx);
            var before = DateTime.UtcNow;
            var res = explicitFalse
                ? await svc.CreateSuscripcionAsync(1, SubReq(1), permitirActivacion: false)
                : await svc.CreateSuscripcionAsync(1, SubReq(1));
            var after = DateTime.UtcNow;
            Assert.Equal(Enums.EstadoSuscripcion.PendientePago, res.Estado);
            ctx.ChangeTracker.Clear();
            var stored = ctx.Suscripciones.Single(s => s.Id_negocio == 1);
            Assert.Equal(Enums.EstadoSuscripcion.PendientePago, stored.Estado);
            Assert.Equal(1, stored.IdPlan);
            Assert.InRange(stored.FechaInicio, before.AddSeconds(-2), after.AddSeconds(2));
            Assert.Equal(stored.FechaInicio.AddMonths(1), stored.FechaFin);
            Assert.Equal(stored.FechaFin, stored.FechaProximoPago);
            Assert.Empty(ctx.PagosSuscripcion);
            Assert.Equal(Enums.EstadoNegocio.Inactivo, ctx.Negocios.Single().Estado);

            var hash = StateHash(ctx);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CreateSuscripcionAsync(1, SubReq(99)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.UpdateSuscripcionAsync(1, SubReq(1)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.UpdateSuscripcionAsync(404, SubReq(1)));
            Assert.Equal(hash, StateHash(ctx));
        }
    }

    [Fact]
    public async Task S2_ClientUpdate_False_RejectsNonActiva_WithByteIdenticalState()
    {
        foreach (var estado in new[] { Enums.EstadoSuscripcion.PendientePago, Enums.EstadoSuscripcion.Vencida, Enums.EstadoSuscripcion.Suspendida, Enums.EstadoSuscripcion.Cancelada })
        {
            using var ctx = NewCtx();
            await SeedPlansAsync(ctx);
            await SeedTenantAsync(ctx, estado);
            var cache = new MemoryCache(new MemoryCacheOptions());
            cache.Set("suscripcion_bloqueada_1", true);
            var hash = StateHash(ctx);
            var svc = NewSubService(ctx, cache);
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.UpdateSuscripcionAsync(1, SubReq(2, Enums.TipoFacturacion.Anual)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => svc.UpdateSuscripcionAsync(1, SubReq(2), permitirActivacion: false));
            Assert.Equal(hash, StateHash(ctx));
            Assert.True(cache.TryGetValue("suscripcion_bloqueada_1", out bool _));
        }
    }

    [Fact]
    public async Task S2_ClientUpdate_False_OnActiva_PlanAndBillingUpdatesStillWork_WithoutActivation()
    {
        using (var ctx = NewCtx())
        {
            await SeedPlansAsync(ctx);
            await SeedTenantAsync(ctx, Enums.EstadoSuscripcion.Activa);
            var svc = NewSubService(ctx);
            var res = await svc.UpdateSuscripcionAsync(1, SubReq(2));
            Assert.Equal(Enums.EstadoSuscripcion.Activa, res.Estado);
            Assert.Equal(2, res.IdPlan);
            Assert.Equal(25m, res.Precio);
            ctx.ChangeTracker.Clear();
            var stored = ctx.Suscripciones.Single();
            Assert.Equal(Enums.EstadoSuscripcion.Activa, stored.Estado);
            Assert.Equal(2, stored.IdPlan);
            Assert.Equal(Enums.EstadoNegocio.Inactivo, ctx.Negocios.Single().Estado);
            Assert.Empty(ctx.PagosSuscripcion);
        }
        using (var ctx = NewCtx())
        {
            await SeedPlansAsync(ctx);
            await SeedTenantAsync(ctx, Enums.EstadoSuscripcion.Activa);
            var svc = NewSubService(ctx);
            var before = DateTime.UtcNow;
            var res = await svc.UpdateSuscripcionAsync(1, SubReq(2, Enums.TipoFacturacion.Anual));
            var after = DateTime.UtcNow;
            Assert.Equal(Enums.EstadoSuscripcion.Activa, res.Estado);
            Assert.Equal(Enums.TipoFacturacion.Anual, res.TipoFacturacion);
            ctx.ChangeTracker.Clear();
            var stored = ctx.Suscripciones.Single();
            Assert.Equal(Enums.TipoFacturacion.Anual, stored.TipoFacturacion);
            Assert.InRange(stored.FechaFin!.Value, before.AddYears(1).AddSeconds(-2), after.AddYears(1).AddSeconds(2));
            Assert.Equal(stored.FechaFin, stored.FechaProximoPago);
            Assert.Equal(Enums.EstadoNegocio.Inactivo, ctx.Negocios.Single().Estado);
            Assert.Empty(ctx.PagosSuscripcion);
        }
    }

    [Fact]
    public async Task S2_SuperAdmin_True_PreservesCreateReactivationAndAuditPaymentBehavior()
    {
        using (var ctx = NewCtx())
        {
            await SeedPlansAsync(ctx);
            ctx.Negocios.Add(new Negocio { Id = 1, Nombre = "N", CUIT = "20-12345678-9", Estado = Enums.EstadoNegocio.Inactivo, Tipo = Enums.TipoNegocio.Ferreteria, FechaInicioActividades = Start });
            await ctx.SaveChangesAsync();
            var svc = NewSubService(ctx);
            var res = await svc.CreateSuscripcionAsync(1, SubReq(1), permitirActivacion: true);
            Assert.Equal(Enums.EstadoSuscripcion.Activa, res.Estado);
            ctx.ChangeTracker.Clear();
            Assert.Equal(Enums.EstadoSuscripcion.Activa, ctx.Suscripciones.Single().Estado);
            Assert.Empty(ctx.PagosSuscripcion);
        }
        using (var ctx = NewCtx())
        {
            await SeedPlansAsync(ctx);
            await SeedTenantAsync(ctx, Enums.EstadoSuscripcion.PendientePago);
            var svc = NewSubService(ctx);
            var res = await svc.UpdateSuscripcionAsync(1, SubReq(2), permitirActivacion: true);
            Assert.Equal(Enums.EstadoSuscripcion.Activa, res.Estado);
            ctx.ChangeTracker.Clear();
            var stored = ctx.Suscripciones.Single();
            Assert.Equal(Enums.EstadoSuscripcion.Activa, stored.Estado);
            Assert.Equal(2, stored.IdPlan);
            Assert.Equal(Start, stored.FechaInicio);
            Assert.Equal(Start.AddMonths(1), stored.FechaFin);
            Assert.Equal(Start.AddMonths(1), stored.FechaProximoPago);
            Assert.Empty(ctx.PagosSuscripcion);
        }
        foreach (var (estado, tipo, monto) in new (Enums.EstadoSuscripcion, Enums.TipoFacturacion, decimal)[]
        {
            (Enums.EstadoSuscripcion.Vencida, Enums.TipoFacturacion.Mensual, 25m),
            (Enums.EstadoSuscripcion.Suspendida, Enums.TipoFacturacion.Anual, 250m)
        })
        {
            using var ctx = NewCtx();
            await SeedPlansAsync(ctx);
            await SeedTenantAsync(ctx, estado);
            ctx.Suscripciones.Single().FechaCancelacion = Start.AddDays(5);
            ctx.Suscripciones.Single().MotivoCancelacion = "old";
            await ctx.SaveChangesAsync();
            var cache = new MemoryCache(new MemoryCacheOptions());
            cache.Set("suscripcion_bloqueada_1", true);
            var svc = NewSubService(ctx, cache);
            var before = DateTime.UtcNow;
            var res = await svc.UpdateSuscripcionAsync(1, SubReq(2, tipo), permitirActivacion: true);
            var after = DateTime.UtcNow;
            Assert.Equal(Enums.EstadoSuscripcion.Activa, res.Estado);
            ctx.ChangeTracker.Clear();
            var stored = ctx.Suscripciones.Single();
            Assert.Equal(Enums.EstadoSuscripcion.Activa, stored.Estado);
            Assert.Equal(tipo, stored.TipoFacturacion);
            Assert.Null(stored.FechaCancelacion);
            Assert.Null(stored.MotivoCancelacion);
            Assert.InRange(stored.FechaInicio, before.AddSeconds(-2), after.AddSeconds(2));
            var expectedEnd = tipo == Enums.TipoFacturacion.Anual ? stored.FechaInicio.AddYears(1) : stored.FechaInicio.AddMonths(1);
            Assert.Equal(expectedEnd, stored.FechaFin);
            Assert.Equal(expectedEnd, stored.FechaProximoPago);
            Assert.Equal(Enums.EstadoNegocio.Activo, ctx.Negocios.Single().Estado);
            var pago = ctx.PagosSuscripcion.Single();
            Assert.Equal(monto, pago.Monto);
            Assert.Equal(Enums.MetodoPagoSuscripcion.Transferencia, pago.Metodo);
            Assert.Equal(Enums.EstadoPago.Exitoso, pago.Estado);
            Assert.False(cache.TryGetValue("suscripcion_bloqueada_1", out bool _));
        }
    }

    [Fact]
    public async Task S2_DefaultsFalse_AndOnlySuperAdminControllerPassesTrue()
    {
        foreach (var t in new[] { typeof(SubNS.ISuscripcionService), typeof(SubNS.SuscripcionService) })
            foreach (var name in new[] { "CreateSuscripcionAsync", "UpdateSuscripcionAsync" })
            {
                var p = t.GetMethods().Single(m => m.Name == name).GetParameters().Single(x => x.Name == "permitirActivacion");
                Assert.True(p.IsOptional);
                Assert.Equal(false, p.DefaultValue);
            }

        var api = ApiDir();
        var files = Directory.GetFiles(api, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains("\\bin\\") && !f.Contains("\\obj\\")).ToList();
        var trueSites = files.SelectMany(f => Regex.Matches(File.ReadAllText(f), @"permitirActivacion\s*:\s*true")
            .Select(_ => Path.GetRelativePath(api, f))).ToList();
        Assert.Equal(2, trueSites.Count);
        Assert.All(trueSites, f => Assert.Equal(Path.Combine("Controllers", "SuperAdmin", "SuperAdminController.cs"), f));

        var superAdminSvc = new Mock<ISuperAdminService>();
        superAdminSvc.Setup(s => s.GetTenantByIdAsync(9)).ReturnsAsync(new Negocio { Id = 9, Nombre = "T" });
        var sub = new Mock<SubNS.ISuscripcionService>();
        sub.Setup(s => s.GetSuscripcionByNegocioAsync(9, It.IsAny<CancellationToken>())).ReturnsAsync((SuscripcionResponse?)null);
        sub.Setup(s => s.CreateSuscripcionAsync(9, It.IsAny<SuscripcionRequest>(), true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SuscripcionResponse { Estado = Enums.EstadoSuscripcion.Activa });
        var ctrl = new SuperAdminController(superAdminSvc.Object, sub.Object, NullLogger<SuperAdminController>.Instance);
        var result = await ctrl.CreateOrUpdateTenantSuscripcion(9, SubReq(1));
        Assert.IsType<CreatedAtActionResult>(result);
        sub.Verify(s => s.CreateSuscripcionAsync(9, It.IsAny<SuscripcionRequest>(), true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task S3_PublicPaymentRemoved_AndPlanesStaysPublic()
    {
        var asm = typeof(TenantController).Assembly;
        Assert.Empty(asm.GetTypes().Where(t => t.Name is "ProcessPaymentRequest" or "PaymentResponse" || t.Name.Contains("ProcessPayment")));
        Assert.Null(typeof(TenantController).GetMethod("ProcessPayment", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static));
        Assert.Null(typeof(ITenantService).GetMethod("ProcessPaymentAsync", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static));
        Assert.Null(typeof(TenantService).GetMethod("ProcessPaymentAsync", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static));
        var routes = new List<string>();
        foreach (var t in asm.GetTypes().Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract))
            foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                foreach (var a in m.GetCustomAttributes().OfType<Microsoft.AspNetCore.Mvc.Routing.IRouteTemplateProvider>())
                    if (a.Template?.Contains("payment", StringComparison.OrdinalIgnoreCase) == true) routes.Add(a.Template);
        Assert.Empty(routes);
        var api = ApiDir();
        Assert.Empty(Directory.GetFiles(api, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains("\\bin\\") && !f.Contains("\\obj\\"))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"ProcessPayment|PaymentResponse|ProcessPaymentRequest|public/payment")));
        Assert.Equal("api/v1/public", typeof(TenantController).GetCustomAttribute<RouteAttribute>()?.Template);
        Assert.Null(typeof(TenantController).GetCustomAttribute<AuthorizeAttribute>());
        Assert.Null(typeof(TenantController).GetMethod(nameof(TenantController.GetPlanes))!.GetCustomAttribute<AuthorizeAttribute>());
        Assert.Equal("planes", typeof(TenantController).GetMethod(nameof(TenantController.GetPlanes))!.GetCustomAttribute<HttpGetAttribute>()?.Template);

        var tenant = new Mock<ITenantService>();
        tenant.Setup(t => t.GetPlanesActivosAsync()).ReturnsAsync(new List<Plan>
        {
            new() { Id = 1, Nombre = "Básico", Descripcion = "Base", PrecioMensual = 10m, PrecioAnual = 100m }
        });
        using var ctx = NewCtx();
        var ctrl = new TenantController(tenant.Object, new Mock<JwtNS.IJwtService>().Object, ctx,
            Microsoft.Extensions.Options.Options.Create(new PublicSignupOptions { Enabled = false }));
        var ok = Assert.IsType<OkObjectResult>(await ctrl.GetPlanes());
        var item = Assert.Single(Assert.IsAssignableFrom<IEnumerable<TenantPlanResponse>>(ok.Value));
        Assert.Equal(("Básico", 10m, 100m), (item.Nombre, item.PrecioMensual, item.PrecioAnual));
    }

    [Fact]
    public async Task S4_FlagOff_Returns404ErrorResponse_EvenForEmptyBody_NoServiceCalls_PlanesRemainPublic()
    {
        using var ctx = NewCtx();
        var tenant = new Mock<ITenantService>();
        tenant.Setup(t => t.GetPlanesActivosAsync()).ReturnsAsync(new List<Plan>
        {
            new() { Id = 1, Nombre = "Básico", Descripcion = "Base", PrecioMensual = 10m, PrecioAnual = 100m }
        });
        await using var app = await StartTenantAppAsync(SignupCfg(false), tenant.Object, ctx, new Mock<JwtNS.IJwtService>().Object);
        using var client = app.GetTestClient();
        foreach (var (url, body) in new (string, object)[]
        {
            ("/api/v1/public/register", RegisterReq()), ("/api/v1/public/trial", TrialReq()),
            ("/api/v1/public/register", new { }), ("/api/v1/public/trial", new { })
        })
        {
            var resp = await client.PostAsync(url, Json(body));
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
            var err = JsonSerializer.Deserialize<ErrorResponse>(await resp.Content.ReadAsStringAsync(), JsonOpts);
            Assert.False(string.IsNullOrWhiteSpace(err!.Error));
        }
        tenant.Verify(t => t.CreateTenantAsync(
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>()), Times.Never);
        var planes = await client.GetAsync("/api/v1/public/planes");
        Assert.Equal(HttpStatusCode.OK, planes.StatusCode);
        var planList = JsonSerializer.Deserialize<List<TenantPlanResponse>>(await planes.Content.ReadAsStringAsync(), JsonOpts);
        var item = Assert.Single(planList!);
        Assert.Equal("Básico", item.Nombre);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/v1/public/payment", Json(new { }))).StatusCode);
        await app.StopAsync();
    }

    [Fact]
    public async Task S4_FlagOn_RegisterCreatesPendingSubscription_AndTrialCreatesActive14DaySubscription()
    {
        using var ctx = NewCtx();
        await SeedPlansAsync(ctx);
        var tenant = new TenantService(ctx, new JwtNS.AuthService(ctx));
        var jwt = JwtSvc();
        await using var app = await StartTenantAppAsync(SignupCfg(true), tenant, ctx, jwt);
        using var client = app.GetTestClient();

        var reg = await client.PostAsync("/api/v1/public/register", Json(RegisterReq("reg@example.com")));
        Assert.Equal(HttpStatusCode.Created, reg.StatusCode);
        var regBody = JsonSerializer.Deserialize<RegisterTenantResponse>(await reg.Content.ReadAsStringAsync(), JsonOpts)!;
        Assert.False(string.IsNullOrWhiteSpace(regBody.Token));
        var principal = new JwtSecurityTokenHandler().ValidateToken(regBody.Token, Tvp(), out _);
        Assert.True(principal.IsInRole("Dueño"));
        ctx.ChangeTracker.Clear();
        var regSub = ctx.Suscripciones.Single(s => s.Id_negocio == regBody.IdNegocio);
        Assert.Equal(Enums.EstadoSuscripcion.PendientePago, regSub.Estado);
        Assert.Equal(Enums.RolUsuario.Dueño, ctx.Usuarios.Single(u => u.Email == "reg@example.com").Rol);
        Assert.Empty(ctx.PagosSuscripcion);

        var trial = await client.PostAsync("/api/v1/public/trial", Json(TrialReq("trial@example.com")));
        Assert.Equal(HttpStatusCode.Created, trial.StatusCode);
        var trialBody = JsonSerializer.Deserialize<RegisterTenantResponse>(await trial.Content.ReadAsStringAsync(), JsonOpts)!;
        Assert.Contains("14", trialBody.Message);
        ctx.ChangeTracker.Clear();
        var trialSub = ctx.Suscripciones.Single(s => s.Id_negocio == trialBody.IdNegocio);
        Assert.Equal(Enums.EstadoSuscripcion.Activa, trialSub.Estado);
        Assert.Equal(Enums.TipoFacturacion.Mensual, trialSub.TipoFacturacion);
        Assert.NotNull(trialSub.FechaFin);
        Assert.Equal(trialSub.FechaInicio.AddDays(14), trialSub.FechaFin);
        Assert.Equal(trialSub.FechaFin, trialSub.FechaProximoPago);
        Assert.Equal(Enums.RolUsuario.Dueño, ctx.Usuarios.Single(u => u.Email == "trial@example.com").Rol);
        Assert.Empty(ctx.PagosSuscripcion);
        await app.StopAsync();
    }

    [Fact]
    public async Task S4_RateLimit_Default5Per60_SharedAcrossBothEndpoints_AndPerIpPartitioned_CustomWindowResets()
    {
        foreach (var name in new[] { nameof(TenantController.RegisterTenant), nameof(TenantController.StartTrial) })
        {
            var attr = typeof(TenantController).GetMethod(name)!.GetCustomAttribute<EnableRateLimitingAttribute>();
            Assert.NotNull(attr);
            Assert.Equal("public-signup", attr!.PolicyName);
        }
        // Default (no config numbers): 5 allowed then 6th 429 across register+trial for one IP.
        using (var ctx = NewCtx())
        {
            var tenant = new Mock<ITenantService>();
            await using var app = await StartTenantAppAsync(SignupCfg(false), tenant.Object, ctx, new Mock<JwtNS.IJwtService>().Object);
            using var client = app.GetTestClient();
            for (var i = 0; i < 5; i++)
                Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync(i % 2 == 0 ? "/api/v1/public/register" : "/api/v1/public/trial", Json(RegisterReq($"r{i}@x.com")))).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync("/api/v1/public/register", Json(RegisterReq("r6@x.com")))).StatusCode);
            tenant.VerifyNoOtherCalls();
            await app.StopAsync();
        }
        // Custom limit 2, different IPs have separate buckets.
        using (var ctx = NewCtx())
        {
            var tenant = new Mock<ITenantService>();
            await using var app = await StartTenantAppAsync(SignupCfg(false, 2, 60), tenant.Object, ctx, new Mock<JwtNS.IJwtService>().Object, ipHeader: true);
            using var client = app.GetTestClient();
            async Task<HttpStatusCode> Post(string ip, string url)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = Json(RegisterReq()) };
                req.Headers.TryAddWithoutValidation("X-Test-Ip", ip);
                using var resp = await client.SendAsync(req);
                return resp.StatusCode;
            }
            Assert.Equal(HttpStatusCode.NotFound, await Post("198.51.100.1", "/api/v1/public/register"));
            Assert.Equal(HttpStatusCode.NotFound, await Post("198.51.100.1", "/api/v1/public/trial"));
            Assert.Equal(HttpStatusCode.TooManyRequests, await Post("198.51.100.1", "/api/v1/public/register"));
            Assert.Equal(HttpStatusCode.NotFound, await Post("198.51.100.2", "/api/v1/public/register"));
            await app.StopAsync();
        }
        // Invalid numeric config falls back to defaults (5/60).
        foreach (var (limit, window) in new[] { ("0", "0"), ("-10", "-5") })
        {
            using var ctx = NewCtx();
            var cfg = SignupCfg(false);
            cfg["PublicSignup:PermitLimit"] = limit;
            cfg["PublicSignup:WindowSeconds"] = window;
            await using var app = await StartTenantAppAsync(cfg, new Mock<ITenantService>().Object, ctx, new Mock<JwtNS.IJwtService>().Object);
            using var client = app.GetTestClient();
            for (var i = 0; i < 5; i++)
                Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/v1/public/register", Json(RegisterReq()))).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync("/api/v1/public/register", Json(RegisterReq()))).StatusCode);
            await app.StopAsync();
        }
        // Window resets after configured 1s.
        using (var ctx = NewCtx())
        {
            await using var app = await StartTenantAppAsync(SignupCfg(false, 1, 1), new Mock<ITenantService>().Object, ctx, new Mock<JwtNS.IJwtService>().Object);
            using var client = app.GetTestClient();
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/v1/public/register", Json(RegisterReq()))).StatusCode);
            Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsync("/api/v1/public/register", Json(RegisterReq()))).StatusCode);
            await Task.Delay(1300);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync("/api/v1/public/register", Json(RegisterReq()))).StatusCode);
            await app.StopAsync();
        }
    }

    [Fact]
    public void S4_OptionsDefaults_AndAppSettingsFlags()
    {
        var d = new PublicSignupOptions();
        Assert.Equal((false, 5, 60), (d.Enabled, d.PermitLimit, d.WindowSeconds));
        var baseDir = AppContext.BaseDirectory;
        IConfiguration Cfg(params string[] files)
        {
            var b = new ConfigurationBuilder().SetBasePath(baseDir);
            foreach (var f in files) b.AddJsonFile(f, optional: false);
            return b.Build();
        }
        Microsoft.Extensions.Options.IOptions<PublicSignupOptions> Bind(IConfiguration c)
        {
            var sc = new ServiceCollection();
            sc.Configure<PublicSignupOptions>(c.GetSection(PublicSignupOptions.SectionName));
            using var sp = sc.BuildServiceProvider();
            return sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PublicSignupOptions>>();
        }
        var prod = Bind(Cfg("appsettings.json")).Value;
        Assert.Equal((false, 5, 60), (prod.Enabled, prod.PermitLimit, prod.WindowSeconds));
        var dev = Bind(Cfg("appsettings.json", "appsettings.Development.json")).Value;
        Assert.Equal((true, 5, 60), (dev.Enabled, dev.PermitLimit, dev.WindowSeconds));
    }


    [Fact]
    public async Task S6_ExistingActiva_ReadableAndPlanUpdateWorks_NoPaymentWritten()
    {
        using var ctx = NewCtx();
        await SeedPlansAsync(ctx);
        await SeedTenantAsync(ctx, Enums.EstadoSuscripcion.Activa, Enums.EstadoNegocio.Activo);
        var hash = StateHash(ctx);
        var svc = NewSubService(ctx);
        var read = await svc.GetSuscripcionByNegocioAsync(1);
        Assert.NotNull(read);
        Assert.Equal(Enums.EstadoSuscripcion.Activa, read!.Estado);
        Assert.Equal(1, read.IdPlan);
        Assert.Equal(10m, read.Precio);
        Assert.Equal(Start.AddMonths(1), read.FechaFin);
        Assert.Equal(hash, StateHash(ctx));

        var updated = await svc.UpdateSuscripcionAsync(1, SubReq(2));
        Assert.Equal(Enums.EstadoSuscripcion.Activa, updated.Estado);
        Assert.Equal(2, updated.IdPlan);
        ctx.ChangeTracker.Clear();
        var stored = ctx.Suscripciones.Single();
        Assert.Equal(Enums.EstadoSuscripcion.Activa, stored.Estado);
        Assert.Equal(2, stored.IdPlan);
        Assert.Equal(Start, stored.FechaInicio);
        Assert.Equal(Start.AddMonths(1), stored.FechaFin);
        Assert.Equal(Enums.EstadoNegocio.Activo, ctx.Negocios.Single().Estado);
        Assert.Empty(ctx.PagosSuscripcion);
    }

    [Theory]
    [InlineData("Mensual", true, Enums.EstadoSuscripcion.Activa)]
    [InlineData("Anual", true, Enums.EstadoSuscripcion.Activa)]
    [InlineData("Mensual", false, Enums.EstadoSuscripcion.PendientePago)]
    [InlineData("Anual", false, Enums.EstadoSuscripcion.PendientePago)]
    public async Task S6_SuperAdminTenantCreation_BehaviorUnchanged(string tipo, bool activar, Enums.EstadoSuscripcion expected)
    {
        using var ctx = NewCtx();
        await SeedPlansAsync(ctx);
        var svc = new SuperAdminService(ctx);
        var email = $"sa-probe-{tipo}-{activar}@example.com";
        var cuit = activar ? "20-77777777-1" : "20-88888888-2";
        var negocio = await svc.CreateTenantAsync(
            email, "Password1!", "Admin", "X", "Negocio Probe", cuit,
            "Calle 1", null, "123", $"contact-{activar}@example.com", null, null,
            Enums.TipoNegocio.Ferreteria, true, 1, tipo, activar);
        Assert.NotNull(negocio);
        ctx.ChangeTracker.Clear();
        var sub = ctx.Suscripciones.Single(s => s.Id_negocio == negocio!.Id);
        Assert.Equal(expected, sub.Estado);
        Assert.Equal(1, sub.IdPlan);
        var expectedTipo = tipo == "Anual" ? Enums.TipoFacturacion.Anual : Enums.TipoFacturacion.Mensual;
        Assert.Equal(expectedTipo, sub.TipoFacturacion);
        var expectedNext = expectedTipo == Enums.TipoFacturacion.Anual ? sub.FechaInicio.AddYears(1) : sub.FechaInicio.AddMonths(1);
        Assert.Equal(expectedNext, sub.FechaProximoPago);
        Assert.Null(sub.FechaFin);
        Assert.Empty(ctx.PagosSuscripcion);
        var user = ctx.Usuarios.Single(u => u.Email == email);
        Assert.Equal(Enums.RolUsuario.Dueño, user.Rol);
        Assert.Equal(negocio!.Id, user.Id_negocio);
    }

    [Fact]
    public void S4_ProgramForwardedHeaders_MustActuallyTrustReverseProxyForPerIpLimiter()
    {
        var program = File.ReadAllText(Path.Combine(ApiDir(), "Program.cs"));
        Assert.Contains("UseForwardedHeaders", program);
        Assert.Contains("ForwardedHeaders.XForwardedFor", program);
        // KnownNetworks = { } / KnownProxies = { } are no-op collection initializers:
        // they leave framework loopback-only defaults, so XFF from a non-loopback
        // reverse proxy (Render) is ignored and all clients share one IP partition.
        Assert.DoesNotMatch(@"Known(Networks|Proxies)\s*=\s*\{\s*\}", program);
    }
}

