using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Microsoft.AspNetCore.Mvc;

namespace ShoppingMall.Api.Infrastructure.Errors;

/// <summary>
/// 統一錯誤格式：RFC 9457 ProblemDetails + code、traceId、errors。
/// 不論錯誤來自框架（404／405／415…）、MVC 模型驗證、例外或自己寫出的回應，都經過 <see cref="Apply"/>。
/// </summary>
public static class ProblemDetailsSetup
{
    public const string CodeKey = "code";
    public const string TraceIdKey = "traceId";
    public const string ErrorsKey = "errors";

    /// <summary>中文直接輸出（不轉成 \uXXXX）；&lt; &gt; &amp; ' 等 HTML 敏感字元仍會跳脫。</summary>
    public static readonly JavaScriptEncoder Encoder = JavaScriptEncoder.Create(UnicodeRanges.All);

    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Encoder = Encoder };

    public static IServiceCollection AddUnifiedProblemDetails(this IServiceCollection services)
    {
        // 必須在 AddControllers／AddProblemDetails 之前註冊，ProblemDetailsService 會選用第一個 CanWrite 的 writer。
        services.AddSingleton<IProblemDetailsWriter, ProblemJsonWriter>();
        services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx => Apply(ctx.HttpContext, ctx.ProblemDetails));
        services.AddExceptionHandler<GlobalExceptionHandler>();
        return services;
    }

    /// <summary>補齊統一格式的欄位；可重複呼叫（idempotent）。</summary>
    public static void Apply(HttpContext http, ProblemDetails pd)
    {
        var status = pd.Status ?? http.Response.StatusCode;
        pd.Status = status;
        pd.Type = null;
        pd.Instance = null;

        if (pd.Extensions.TryGetValue(CodeKey, out var existing) && existing is string)
        {
            // 自己產生的錯誤：title／detail 已設定
        }
        else
        {
            // 框架產生的錯誤：依狀態碼補上錯誤碼與中文 title，不沿用框架的英文 detail
            var code = ErrorCodes.FromStatus(status);
            pd.Extensions[CodeKey] = code;
            pd.Title = ErrorCodes.Title(code);
            pd.Detail = null;
        }

        // 內建的 traceId 為 Activity.Current?.Id（W3C 格式），一律覆寫成 CorrelationId
        pd.Extensions[TraceIdKey] = http.TraceIdentifier;
        pd.Extensions.Remove("requestId");

        if (!pd.Extensions.TryGetValue(ErrorsKey, out var errors) || errors is not IReadOnlyList<ApiError>)
            pd.Extensions[ErrorsKey] = Array.Empty<ApiError>();
    }

    /// <summary>
    /// 一律輸出 application/problem+json。內建 writer 在 Accept 不含 JSON 時（如 Accept: text/html）會放棄寫入，
    /// 導致回應沒有 body，所以以此取代。
    /// </summary>
    private sealed class ProblemJsonWriter : IProblemDetailsWriter
    {
        public bool CanWrite(ProblemDetailsContext context) => true;

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            Apply(context.HttpContext, context.ProblemDetails);
            var task = context.HttpContext.Response.WriteAsJsonAsync(
                context.ProblemDetails, JsonOptions, "application/problem+json", context.HttpContext.RequestAborted);
            return new ValueTask(task);
        }
    }
}
