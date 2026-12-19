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
