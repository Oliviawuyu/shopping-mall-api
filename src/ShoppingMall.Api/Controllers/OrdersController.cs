using Microsoft.AspNetCore.Mvc;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Services;

namespace ShoppingMall.Api.Controllers;

[Route("api/orders")]
public sealed class OrdersController : ApiControllerBase
{
    private readonly OrderService _orders;

    public OrdersController(OrderService orders)
    {
        _orders = orders;
    }

    public const string ReplayedHeader = "Idempotent-Replayed";
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;

    /// <summary>Step 2：訂單檢核。通過回傳摘要與 validationToken（5 分鐘內有效）。</summary>
    [HttpPost("validate")]
    public async Task<ResponseData<ValidateOrderResponse>> Validate(ValidateOrderRequest request, CancellationToken ct)
    {
        var result = await _orders.ValidateAsync(CurrentUser, request, ct);
        return new ResponseData<ValidateOrderResponse>(result);
    }

    /// <summary>
    /// Step 3：建立訂單。需帶 Idempotency-Key（UUID）。
    /// 同 Key 同內容重送：回 201 與原訂單，並帶 Idempotent-Replayed: true。
    /// </summary>
    [HttpPost]
    [RequireIdempotencyKey]
    [ProducesResponseType<ResponseData<OrderResponse>>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(
        CreateOrderRequest request,
        // 只為了讓 Swagger 顯示這個標頭；實際的檢查與取值在 RequireIdempotencyKey
        [FromHeader(Name = RequireIdempotencyKeyAttribute.HeaderName)] string? idempotencyKey,
        CancellationToken ct)
    {
        var result = await _orders.CreateAsync(CurrentUser, request, RequireIdempotencyKeyAttribute.Get(HttpContext), ct);
        if (result.Replayed) Response.Headers[ReplayedHeader] = "true";

        // 建立成功：HTTP 狀態碼與內容的 code 都是 201
        var response = new ResponseData<OrderResponse>(result.Order, StatusCodes.Status201Created);
        return StatusCode(StatusCodes.Status201Created, response);
    }

    /// <summary>我的訂單，由新到舊，分頁。參數規則與商品清單相同：超出範圍會調整成合理的值。</summary>
    [HttpGet]
    public ResponseData<PagedResponse<OrderListItemResponse>> GetPage(
        [FromQuery] int page = 1, [FromQuery] int pageSize = DefaultPageSize)
    {
        page = Math.Max(1, page);
        pageSize = pageSize < 1 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);

        var result = _orders.GetPage(CurrentUser, page, pageSize);
        return new ResponseData<PagedResponse<OrderListItemResponse>>(result);
    }

    /// <summary>訂單詳細。只能查自己的訂單；別人的或不存在都回 404。</summary>
    [HttpGet("{orderId}")]
    public ResponseData<OrderResponse> Get(string orderId)
    {
        var order = _orders.Get(CurrentUser, orderId);
        return new ResponseData<OrderResponse>(order);
    }
}
