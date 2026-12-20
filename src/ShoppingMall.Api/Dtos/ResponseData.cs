using System.Text.Json.Serialization;
using ShoppingMall.Api.Infrastructure.Errors;

namespace ShoppingMall.Api.Dtos;

/// <summary>
/// 所有 API 的統一回應格式，成功與失敗都一樣。
/// 成功：{ "code": 200, "message": "Success", "isSuccess": true, "data": { ... } }
/// 失敗：{ "code": 422, "message": "庫存不足", "isSuccess": false, "data": null,
///         "errorCode": "OUT_OF_STOCK", "errors": [ ... ], "traceId": "..." }
/// HTTP 狀態碼與 code 相同：失敗不會回 200，前端、監控工具看狀態碼就知道結果。
/// </summary>
public sealed class ResponseData<T>
{
    /// <summary>成功。</summary>
    public ResponseData(T data, int code = StatusCodes.Status200OK)
    {
        Code = code;
        Message = "Success";
        IsSuccess = true;
        Data = data;
    }

    /// <summary>失敗。由 ErrorWriter 統一產生，其他地方只要丟出例外。</summary>
    public ResponseData(int code, string message, string errorCode, IReadOnlyList<ApiError> errors, string traceId)
    {
        Code = code;
        Message = message;
        IsSuccess = false;
        ErrorCode = errorCode;
        Errors = errors;
        TraceId = traceId;
    }

    public int Code { get; }
    public string Message { get; }
    public bool IsSuccess { get; }
    public T? Data { get; }

    // ── 以下只有失敗時才會輸出

    /// <summary>錯誤碼，例如 OUT_OF_STOCK。前端依它判斷要做什麼。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ErrorCode { get; }

    /// <summary>錯誤明細，可能有好幾筆；沒有明細時為空陣列。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ApiError>? Errors { get; }

    /// <summary>與 X-Correlation-Id 標頭相同，用來對照後端日誌。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TraceId { get; }
}
