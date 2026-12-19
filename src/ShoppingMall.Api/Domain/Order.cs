namespace ShoppingMall.Api.Domain;

public enum OrderStatus
{
    Created,
}

/// <summary>收件資料（個資：不寫入日誌、只有本人可讀）。</summary>
public sealed record Recipient(string Name, string Phone, string Address);

/// <summary>訂單明細。商品名稱與單價為下單當下的快照，之後商品改價不影響已成立的訂單。</summary>
public sealed record OrderItem(string ProductId, string ProductName, int Quantity, decimal UnitPrice, decimal LineAmount);

/// <summary>訂單主檔。建立後不再修改（作業不做退貨與取消）。</summary>
public sealed class Order
{
    public required string OrderId { get; init; }
    public required string Username { get; init; }
    public required IReadOnlyList<OrderItem> Items { get; init; }
    public required decimal TotalAmount { get; init; }
    public required Recipient Recipient { get; init; }
    public required string Remark { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required string IdempotencyKey { get; init; }
    public OrderStatus Status { get; init; } = OrderStatus.Created;
}
