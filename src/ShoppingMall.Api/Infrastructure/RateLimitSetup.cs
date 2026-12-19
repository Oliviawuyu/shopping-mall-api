using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Logging;

namespace ShoppingMall.Api.Infrastructure;

/// <summary>每分鐘上限，放在設定檔（RateLimit 區段），整合測試可調高或調低。</summary>
public sealed class RateLimitSettings
{
    public int LoginPerMinute { get; set; } = 10;
}

/// <summary>
/// 限流（簡化版）：只做登入限流，其餘（refresh、trade、orders-read、global）未實作。
/// - login：依 IP，防暴力嘗試密碼（帳號鎖定只擋單一帳號，換帳號猜要靠這條）
/// 固定時間窗（Fixed Window）：每分鐘重新計數，最容易理解；不排隊，超過直接回 429。
/// </summary>
public static class RateLimitSetup
{
    public const string Login = "login";
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services)
    {
        services.AddOptions<RateLimitSettings>()
            .BindConfiguration("RateLimit")
            .Validate(s => s.LoginPerMinute > 0, "RateLimit 的上限必須大於 0")
            .ValidateOnStart();

        services.AddRateLimiter(o =>
        {
            o.AddPolicy(Login, http => FixedWindow(
                $"ip:{ClientIp(http)}", Settings(http).LoginPerMinute));

            o.OnRejected = async (ctx, _) =>
            {
                var http = ctx.HttpContext;
                if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();

                http.RequestServices.GetRequiredService<IAuditLogger>().Write(new AuditEvent(
                    "RATE_LIMITED", false, http.User.Identity?.Name, ErrorCodes.TooManyRequests,
                    new Dictionary<string, object?> { ["Path"] = http.Request.Path.Value }));

                await ErrorWriter.WriteAsync(http, StatusCodes.Status429TooManyRequests, ErrorCodes.TooManyRequests);
            };
        });
        return services;
    }

    private static RateLimitPartition<string> FixedWindow(string key, int limit) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = Window,
            QueueLimit = 0,
        });

    // 設定在請求時才讀取（不是在 Program 啟動時讀），整合測試注入的設定才會生效
    private static RateLimitSettings Settings(HttpContext http) =>
        http.RequestServices.GetRequiredService<IOptions<RateLimitSettings>>().Value;

    private static string ClientIp(HttpContext http) =>
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
