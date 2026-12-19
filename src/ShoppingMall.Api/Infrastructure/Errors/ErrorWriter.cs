using Microsoft.AspNetCore.Mvc;

namespace ShoppingMall.Api.Infrastructure.Errors;

/// <summary>
/// 自己產生的錯誤回應（JWT 401、限流 429、例外）一律經由這裡輸出，確保格式一致。
/// </summary>
public static class ErrorWriter
{
    public static ProblemDetails Create(
        HttpContext http, int status, string code, string? detail = null, IReadOnlyList<ApiError>? errors = null)
    {
        var pd = new ProblemDetails
        {
            Status = status,
            Title = ErrorCodes.Title(code),
            Detail = detail,
        };
        pd.Extensions[ProblemDetailsSetup.CodeKey] = code;
        pd.Extensions[ProblemDetailsSetup.ErrorsKey] = errors ?? [];
        ProblemDetailsSetup.Apply(http, pd);
        return pd;
    }

    public static async Task WriteAsync(
        HttpContext http, int status, string code, string? detail = null, IReadOnlyList<ApiError>? errors = null)
    {
        http.Response.StatusCode = status;
        var pd = Create(http, status, code, detail, errors);
        var service = http.RequestServices.GetRequiredService<IProblemDetailsService>();
        await service.WriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = pd });
    }
}
