namespace ShoppingMall.Api.Domain;

public enum ProductStatus
{
    Active,
    Discontinued,
}

public sealed class Product
{
    public required string ProductId { get; init; }
    public required string Name { get; init; }
    public required string Series { get; init; }
    public required string Description { get; init; }

    // 價格與庫存只能在該商品的鎖內修改。
    // int 的讀取為原子操作，鎖外可讀來顯示；decimal 不是，鎖外讀價格只用於顯示與 validate。
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public ProductStatus Status { get; set; }
}
