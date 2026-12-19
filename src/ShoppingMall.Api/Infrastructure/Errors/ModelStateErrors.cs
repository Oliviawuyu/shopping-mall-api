using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ShoppingMall.Api.Infrastructure.Errors;

/// <summary>
/// 把框架的 400（ValidationProblemDetails，errors 為字典）轉成統一格式：
/// errors[] 陣列、欄位為 camelCase、去掉 JSON 路徑的 "$."、message 用固定文字（不回傳輸入值）。
/// </summary>
public static class ModelStateErrors
{
    private const string FormatMessage = "格式不正確";

    public static IActionResult ToResponse(ActionContext context)
    {
        var errors = ToApiErrors(context.ModelState);
        var pd = ErrorWriter.Create(
            context.HttpContext, StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed,
            $"有 {errors.Count} 個欄位格式不正確", errors);

        return new ObjectResult(pd)
        {
            StatusCode = StatusCodes.Status400BadRequest,
            ContentTypes = { "application/problem+json" },
        };
    }

    public static IReadOnlyList<ApiError> ToApiErrors(ModelStateDictionary modelState)
    {
        var invalid = modelState
            .Where(kv => kv.Value is { Errors.Count: > 0 })
            .Select(kv => kv.Key)
            .ToList();

        // JSON 解析失敗時，框架除了 "$.xxx" 之外還會多一筆「參數必填」的錯誤（key 為參數名稱），只保留 JSON 路徑的那筆
        if (invalid.Any(k => k.StartsWith('$')))
            invalid = invalid.Where(k => k.StartsWith('$')).ToList();

        return invalid
            .Select(ToFieldName)
            .Distinct(StringComparer.Ordinal)
            .Select(field => new ApiError(field, ErrorCodes.ValidationFailed, FormatMessage))
            .ToList();
    }

    /// <summary>"$.items[1].quantity" / "Items[1].Quantity" → "items[1].quantity"；空字串（body 為空）→ null。</summary>
    public static string? ToFieldName(string key)
    {
        if (key.StartsWith("$.", StringComparison.Ordinal)) key = key[2..];
        else if (key == "$") key = "";

        if (key.Length == 0) return null;

        var sb = new StringBuilder(key.Length);
        var startOfSegment = true;
        foreach (var ch in key)
        {
            sb.Append(startOfSegment ? char.ToLowerInvariant(ch) : ch);
            startOfSegment = ch == '.';
        }
        return sb.ToString();
    }
}
