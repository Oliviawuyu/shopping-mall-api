namespace ShoppingMall.Api.Middleware;

/// <summary>
/// 安全標頭。以 OnStarting 寫入，例外處理清除標頭後產生的 500 也會帶到。
/// API 的 CSP 只套用在 /api；網頁的 CSP 由前端 repo 的靜態伺服器負責。
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext ctx)
    {
        ctx.Response.OnStarting(() =>
        {
            var h = ctx.Response.Headers;
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h.CacheControl = "no-store";
            if (ctx.Request.Path.StartsWithSegments("/api"))
                h.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
            return Task.CompletedTask;
        });
        return next(ctx);
    }
}
