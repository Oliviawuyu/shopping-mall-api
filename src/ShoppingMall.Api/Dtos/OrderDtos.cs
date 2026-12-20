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
    public static OrderLineResponse From(OrderItem item)
    {
        return new OrderLineResponse(
            item.ProductId,
            item.ProductName,
            item.Quantity,
            item.UnitPrice,
            item.LineAmount);
    }
}

public sealed record RecipientResponse(string Name, string Phone, string Address)
{
    public static RecipientResponse From(Recipient recipient)
    {
        return new RecipientResponse(recipient.Name, recipient.Phone, recipient.Address);
    }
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
    public static OrderResponse From(Order order, decimal? remainingBalance = null)
    {
        return new OrderResponse(
            order.OrderId,
            order.Status,
            order.CreatedAt.UtcDateTime,
            order.Items.Select(item => OrderLineResponse.From(item)).ToList(),
            order.TotalAmount,
            RecipientResponse.From(order.Recipient),
            order.Remark,
            remainingBalance);
    }
}

/// <summary>「我的訂單」清單的一列。含收件資料（個資），只會回傳給訂單本人；商品明細要再查訂單詳細。</summary>
public sealed record OrderListItemResponse(
    string OrderId, DateTime CreatedAt, int TotalQuantity, decimal TotalAmount, OrderStatus Status,
    RecipientResponse Recipient)
{
    public static OrderListItemResponse From(Order order)
    {
        return new OrderListItemResponse(
            order.OrderId,
            order.CreatedAt.UtcDateTime,
            order.Items.Sum(item => item.Quantity),
            order.TotalAmount,
            order.Status,
            RecipientResponse.From(order.Recipient));
    }
}
