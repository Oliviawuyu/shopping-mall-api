using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Dtos;

/// <summary>清單不含 description。stock 僅供顯示，是否可購買以下單時檢核為準。</summary>
public sealed record ProductResponse(
    string ProductId, string Name, string Series, decimal Price, int Stock, ProductStatus Status)
{
    public static ProductResponse From(Product product)
    {
        return new ProductResponse(
            product.ProductId,
            product.Name,
            product.Series,
            product.Price,
            product.Stock,
            product.Status);
    }
}
