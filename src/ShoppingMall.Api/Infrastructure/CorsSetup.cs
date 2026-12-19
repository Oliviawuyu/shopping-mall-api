using ShoppingMall.Api.Middleware;

namespace ShoppingMall.Api.Infrastructure;

public sealed class CorsSettings
{
    public const string Section = "Cors";
    public string[] AllowedOrigins { get; set; } = [];
}

/// <summary>CORS 白名單，完全比對，不使用萬用字元，不啟用 AllowCredentials。</summary>
public static class CorsSetup
{
    public const string PolicyName = "frontend";

    public static IServiceCollection AddFrontendCors(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<CorsSettings>()
            .Bind(config.GetSection(CorsSettings.Section))
            .Validate(s => s.AllowedOrigins.All(o => o != "*" && Uri.IsWellFormedUriString(o, UriKind.Absolute)),
                "Cors:AllowedOrigins 必須是完整的來源網址，不可使用 *")
            .ValidateOnStart();

        var origins = config.GetSection(CorsSettings.Section).Get<CorsSettings>()?.AllowedOrigins ?? [];

        services.AddCors(o => o.AddPolicy(PolicyName, p => p
            .WithOrigins(origins)
            .WithMethods("GET", "POST")
            .WithHeaders("Authorization", "Content-Type", "Idempotency-Key", CorrelationIdMiddleware.HeaderName)
            .WithExposedHeaders(CorrelationIdMiddleware.HeaderName, "Retry-After", "Idempotent-Replayed")
            .SetPreflightMaxAge(TimeSpan.FromSeconds(600))));

        return services;
    }
}
