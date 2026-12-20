using System.Text.RegularExpressions;

namespace ShoppingMall.Api.Middleware;

/// <summary>
/// 每個請求一個 CorrelationId，寫入 TraceIdentifier（錯誤回應的 traceId）、回應標頭與日誌 scope。
/// 前端傳入的值只接受英數與 '-'（8～64 字），否則改用新值，防止 Log Injection。
/// </summary>
public sealed class CorrelationIdMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public const string HeaderName = "X-Correlation-Id";

    // 白名單：只允許英數與 '-'，長度 8～64。static 只建立一次，Compiled 讓比對更快
    private static readonly Regex ValidId = new(@"^[A-Za-z0-9-]{8,64}\z", RegexOptions.Compiled);

    public async Task InvokeAsync(HttpContext ctx)
    {
        var incoming = ctx.Request.Headers[HeaderName].FirstOrDefault();
        var id = incoming is not null && ValidId.IsMatch(incoming) ? incoming : Guid.NewGuid().ToString("N");

        ctx.TraceIdentifier = id;

        // 用 OnStarting：例外處理會 Response.Clear() 清掉已設定的標頭，送出前才寫入，500 也會帶到
        ctx.Response.OnStarting(() =>
        {
            ctx.Response.Headers[HeaderName] = id;
            return Task.CompletedTask;
        });

        using (_logger.BeginScope("CorrelationId:{CorrelationId}", id))
        {
            await _next(ctx);
        }
    }
}
