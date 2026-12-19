using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Dtos;

// ── 請求
// DTO 只做「格式層」檢查（400）：items／recipient 本身缺少、備註超過 200 字。
// 業務規則（列數、數量 1～99、收件資料格式…）一律交給 OrderValidator（422），才能一次回傳所有錯誤。
// 前端不傳價格：請求若帶 price 欄位，會因「未知欄位」被拒絕（400）。

public sealed record OrderItemRequest(string? ProductId, int Quantity);

public sealed record RecipientRequest(string? Name, string? Phone, string? Address);

public sealed record ValidateOrderRequest(
    [Required] List<OrderItemRequest?>? Items,
    [Required] RecipientRequest? Recipient,
    [StringLength(200)] string? Remark);

public sealed record CreateOrderRequest(
    [Required] List<OrderItemRequest?>? Items,
    [Required] RecipientRequest? Recipient,
    [StringLength(200)] string? Remark,
    string? ValidationToken);

// ── 回應

public sealed record OrderLineResponse(string ProductId, string Name, int Quantity, decimal UnitPrice, decimal LineAmount)
{
    public static OrderLineResponse From(OrderItem i) => new(i.ProductId, i.ProductName, i.Quantity, i.UnitPrice, i.LineAmount);
}

public sealed record RecipientResponse(string Name, string Phone, string Address)
{
    public static RecipientResponse From(Recipient r) => new(r.Name, r.Phone, r.Address);
}

public sealed record OrderSummary(
    IReadOnlyList<OrderLineResponse> Items,
    decimal TotalAmount,
    string Currency,
    decimal AvailableBalance,
    RecipientResponse Recipient,
    string Remark);

/// <summary>檢核通過的回應。validationToken 於 5 分鐘內有效，建單時帶回。</summary>
public sealed record ValidateOrderResponse(OrderSummary Summary, string ValidationToken, DateTime ExpiresAt);

/// <summary>remainingBalance 只在建單回應中出現（訂單詳細不含）。</summary>
public sealed record OrderResponse(
    string OrderId,
    OrderStatus Status,
    DateTime CreatedAt,
    IReadOnlyList<OrderLineResponse> Items,
    decimal TotalAmount,
    RecipientResponse Recipient,
    string Remark,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? RemainingBalance = null)
{
    public static OrderResponse From(Order o, decimal? remainingBalance = null) => new(
        o.OrderId, o.Status, o.CreatedAt.UtcDateTime,
        o.Items.Select(OrderLineResponse.From).ToList(),
        o.TotalAmount, RecipientResponse.From(o.Recipient), o.Remark, remainingBalance);
}
