using Microsoft.AspNetCore.Mvc.Filters;
using ShoppingMall.Api.Infrastructure.Errors;

namespace ShoppingMall.Api.Controllers;

/// <summary>
/// 檢查 Idempotency-Key 標頭：必須是 UUID（8-4-4-4-12），缺少或格式不符回 400 IDEMPOTENCY_KEY_INVALID。
/// 以 Resource Filter 實作：在「讀 body、模型繫結」之前執行，所以 Key 與 body 都錯時，回的是 Key 的錯誤。
/// 通過後把 Key 轉小寫存進 HttpContext.Items，大小寫不同的同一個 UUID 視為同一把 Key。
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequireIdempotencyKeyAttribute : Attribute, IResourceFilter
{
    public const string HeaderName = "Idempotency-Key";
    private const string ItemKey = "IdempotencyKey";

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var values = context.HttpContext.Request.Headers[HeaderName];
        if (values.Count != 1 || !Guid.TryParseExact(values[0], "D", out _))
            throw new AppException(StatusCodes.Status400BadRequest, ErrorCodes.IdempotencyKeyInvalid);

        context.HttpContext.Items[ItemKey] = values[0]!.ToLowerInvariant();
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }

    public static string Get(HttpContext http)
    {
        return http.Items[ItemKey] as string
            ?? throw new InvalidOperationException($"{nameof(RequireIdempotencyKeyAttribute)} is not applied");
    }
}
