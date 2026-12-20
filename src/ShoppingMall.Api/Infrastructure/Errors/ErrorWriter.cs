using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using ShoppingMall.Api.Dtos;

namespace ShoppingMall.Api.Infrastructure.Errors;

/// <summary>
/// 所有錯誤回應（例外、未登入 401、限流 429、框架的 404／405／415…）都經由這裡輸出，確保格式一致。
/// </summary>
public static class ErrorWriter
{
    /// <summary>中文直接輸出（不轉成 \uXXXX）；&lt; &gt; &amp; ' 等 HTML 敏感字元仍會跳脫。</summary>
    public static readonly JavaScriptEncoder Encoder = JavaScriptEncoder.Create(UnicodeRanges.All);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Encoder = Encoder };

    /// <summary>產生失敗的回應內容。失敗時沒有 data，所以型別用 object。</summary>
    public static ResponseData<object> Create(
        HttpContext http, int status, string errorCode, IReadOnlyList<ApiError>? errors = null)
    {
        return new ResponseData<object>(
            status, ErrorCodes.Message(errorCode), errorCode, errors ?? [], http.TraceIdentifier);
    }

    public static Task WriteAsync(
        HttpContext http, int status, string errorCode, IReadOnlyList<ApiError>? errors = null)
    {
        http.Response.StatusCode = status;
        return http.Response.WriteAsJsonAsync(
            Create(http, status, errorCode, errors), JsonOptions, http.RequestAborted);
    }
}
