using System.Threading.RateLimiting;
using API.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace API.RateLimiting
{
    /// <summary>
    /// Rate limiting por IP (ventana fija) para los endpoints públicos de registro y trial.
    /// </summary>
    public static class PublicSignupRateLimiter
    {
        public const string PolicyName = "public-signup";

        public static IServiceCollection AddPublicSignupRateLimiter(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            var signupOptions = PublicSignupOptions.FromConfiguration(configuration);
            var permitLimit = signupOptions.PermitLimit;
            var windowSeconds = signupOptions.WindowSeconds;

            services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.AddPolicy(PolicyName, httpContext =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = permitLimit,
                            Window = TimeSpan.FromSeconds(windowSeconds),
                            QueueLimit = 0,
                            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
                        }));
            });

            return services;
        }
    }
}
