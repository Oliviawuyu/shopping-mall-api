namespace ShoppingMall.Api.Logging;

/// <summary>稽核事件。Data 只放需要的欄位，不放密碼、Token、收件資料。</summary>
public sealed record AuditEvent(
    string EventType,
    bool Success,
    string? Username,
    string? ReasonCode = null,
    IReadOnlyDictionary<string, object?>? Data = null);

public interface IAuditLogger
{
    void Write(AuditEvent e);
}

/// <summary>
/// 簡化版稽核日誌：以 ILogger 結構化日誌輸出，固定欄位 LogType = Audit，不另寫檔案。
/// 自動補上 ClientIp；CorrelationId 由 CorrelationIdMiddleware 的 logging scope 帶入。
/// 不要在持有鎖時呼叫。
/// </summary>
public sealed class AuditLogger(ILogger<AuditLogger> logger, IHttpContextAccessor http) : IAuditLogger
{
    public void Write(AuditEvent e)
    {
        var ip = http.HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var level = e.Success ? LogLevel.Information : LogLevel.Warning;

        using (logger.BeginScope(new Dictionary<string, object?>
               {
                   ["LogType"] = "Audit",
                   ["Data"] = e.Data,
               }))
        {
            logger.Log(level,
                "Audit {EventType} {Outcome} user={Username} ip={ClientIp} reason={ReasonCode}",
                e.EventType, e.Success ? "Success" : "Failure", e.Username ?? "anonymous", ip, e.ReasonCode);
        }
    }
}

/// <summary>日誌遮罩。</summary>
public static class LogMask
{
    /// <summary>"demo" → "de***"。只保留前兩個英數字元，其餘字元（含控制字元）一律不輸出，避免 Log Injection。</summary>
    public static string User(string? username)
    {
        if (string.IsNullOrEmpty(username)) return "***";
        var head = new string(username.Take(2).Select(c => char.IsAsciiLetterOrDigit(c) ? c : '?').ToArray());
        return head + "***";
    }
}
