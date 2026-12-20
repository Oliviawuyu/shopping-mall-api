using Microsoft.AspNetCore.Diagnostics;

namespace ShoppingMall.Api.Infrastructure.Errors;

/// <summary>
/// 例外 → 統一回應格式（ResponseData）。
/// .NET 10 起，TryHandleAsync 回傳 true 時框架不再自動記錄例外，所以未預期的例外在這裡自己記錄 Error。
/// 回應永遠不含堆疊或內部訊息。
/// </summary>
public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        switch (exception)
        {
            case AppException app:
                // 可預期的錯誤（例如庫存不足）：不是系統問題，不記堆疊
                _logger.LogDebug("Handled application error {Code}", app.Code);
                await ErrorWriter.WriteAsync(http, app.Status, app.Code, app.Errors);
                return true;

            case BadHttpRequestException bad:
                // Kestrel 產生的請求錯誤，例如超過 MaxRequestBodySize → 413
                var code = bad.StatusCode == StatusCodes.Status413PayloadTooLarge
                    ? ErrorCodes.PayloadTooLarge
                    : ErrorCodes.FromStatus(bad.StatusCode);
                _logger.LogWarning("Bad HTTP request {StatusCode}", bad.StatusCode);
                await ErrorWriter.WriteAsync(http, bad.StatusCode, code);
                return true;

            case OperationCanceledException when http.RequestAborted.IsCancellationRequested:
                // 用戶端已中斷連線，不需要回應
                http.Response.StatusCode = 499;
                return true;

            default:
                _logger.LogError(exception, "Unhandled exception");
                await ErrorWriter.WriteAsync(http, StatusCodes.Status500InternalServerError, ErrorCodes.InternalError);
                return true;
        }
    }
}
