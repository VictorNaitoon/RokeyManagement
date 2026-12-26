using System.Reflection;
using System.Security.Claims;
using API.Controllers.Suscripcion;
using API.Controllers.Tenant;
using API.Middleware;
using API.Models;
using API.Services.Suscripcion;
using API.Services.Tenant;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace API.Tests.Suscripcion;

public class SubscriptionGuardTests
{
    [Theory]
    [InlineData(nameof(SuscripcionController.CreateSuscripcion))]
    [InlineData(nameof(SuscripcionController.UpdateSuscripcion))]
    [InlineData(nameof(SuscripcionController.CancelSuscripcion))]
    public void SuscripcionMutations_RequireDuenoRole(string actionName)
    {
        var method = typeof(SuscripcionController).GetMethod(actionName);

        Assert.NotNull(method);
        var attr = method!.GetCustomAttribute<AuthorizeAttribute>();
        Assert.NotNull(attr);
        Assert.Equal("Dueño", attr!.Roles);
    }

    [Fact]
    public void PublicPaymentAction_IsRemoved()
    {
        Assert.Null(typeof(TenantController).GetMethod("ProcessPayment", BindingFlags.Public | BindingFlags.Instance));
        Assert.Null(typeof(ITenantService).GetMethod("ProcessPaymentAsync"));
        Assert.Null(typeof(TenantController).Assembly.GetType("API.DTO.Request.ProcessPaymentRequest"));
        Assert.Null(typeof(TenantController).Assembly.GetType("API.DTO.Request.PaymentResponse"));
    }

    [Theory]
    [InlineData(nameof(TenantController.RegisterTenant))]
    [InlineData(nameof(TenantController.StartTrial))]
    public void PublicSignupActions_HaveSignupRateLimitPolicy(string actionName)
    {
        var method = typeof(TenantController).GetMethod(actionName);

        Assert.NotNull(method);
        var attr = method!.GetCustomAttribute<EnableRateLimitingAttribute>();
        Assert.NotNull(attr);
        Assert.Equal("public-signup", attr!.PolicyName);
    }

    [Fact]
    public async Task Middleware_BlocksPostToSuscripcion_WhenTenantCannotOperate()
    {
        var nextCalled = false;
        var middleware = new SubscriptionBlockingMiddleware(
            _ => { nextCalled = true; return Task.CompletedTask; },
            NullLogger<SubscriptionBlockingMiddleware>.Instance);
        var context = CreateContext("POST");
        var cache = new MemoryCache(new MemoryCacheOptions());
        var auth = new Mock<IAuthService>();
        auth.Setup(a => a.CanNegocioOperarAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        auth.Setup(a => a.GetMensajeBloqueoAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync("bloqueado");

        await middleware.InvokeAsync(context, cache, auth.Object);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task Middleware_StillAllowsGetSuscripcion_WhenTenantCannotOperate()
    {
        var nextCalled = false;
        var middleware = new SubscriptionBlockingMiddleware(
            _ => { nextCalled = true; return Task.CompletedTask; },
            NullLogger<SubscriptionBlockingMiddleware>.Instance);
        var context = CreateContext("GET");
        var cache = new MemoryCache(new MemoryCacheOptions());
        var auth = new Mock<IAuthService>();

        await middleware.InvokeAsync(context, cache, auth.Object);

        Assert.True(nextCalled);
        auth.Verify(a => a.CanNegocioOperarAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static DefaultHttpContext CreateContext(string method)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = "/api/v1/suscripcion";
        context.Response.Body = new MemoryStream();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("rol", "Dueño"),
            new Claim("negocioId", "1"),
            new Claim(ClaimTypes.Role, "Dueño")
        }, "Test"));
        return context;
    }
}
