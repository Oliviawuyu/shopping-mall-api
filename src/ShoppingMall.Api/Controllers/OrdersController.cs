using Microsoft.AspNetCore.Mvc;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Services;

namespace ShoppingMall.Api.Controllers;

[Route("api/orders")]
public sealed class OrdersController(OrderService orders) : ApiControllerBase
{
    public const string ReplayedHeader = "Idempotent-Replayed";

    /// <summary>Step 2：訂單檢核。通過回傳摘要與 validationToken（5 分鐘內有效）。</summary>
    [HttpPost("validate")]
    [Consumes("application/json")]
    public Task<ValidateOrderResponse> Validate(ValidateOrderRequest request, CancellationToken ct) =>
        orders.ValidateAsync(CurrentUser, request, ct);

    /// <summary>
    /// Step 3：建立訂單。需帶 Idempotency-Key（UUID）。
    /// 同 Key 同內容重送：回 201 與原訂單，並帶 Idempotent-Replayed: true。
    /// </summary>
    [HttpPost]
    [Consumes("application/json")]
    [RequireIdempotencyKey]
    [ProducesResponseType<OrderResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        CreateOrderRequest request,
        // 只為了讓 Swagger 顯示這個標頭；實際的檢查與取值在 RequireIdempotencyKey
        [FromHeader(Name = RequireIdempotencyKeyAttribute.HeaderName)] string? idempotencyKey,
        CancellationToken ct)
    {
        var result = await orders.CreateAsync(CurrentUser, request, RequireIdempotencyKeyAttribute.Get(HttpContext), ct);
        if (result.Replayed) Response.Headers[ReplayedHeader] = "true";
        return CreatedAtAction(nameof(Get), new { orderId = result.Order.OrderId }, result.Order);
    }

    /// <summary>訂單詳細。只能查自己的訂單；別人的或不存在都回 404。</summary>
    [HttpGet("{orderId}")]
    public OrderResponse Get(string orderId) => orders.Get(CurrentUser, orderId);
}
