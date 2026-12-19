using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

public interface IProductRepository
{
    /// <summary>全部商品，依固定順序（Seed 資料的順序：iPhone → Watch → MacBook → iPad → AirPods → Mac）。</summary>
    IReadOnlyList<Product> GetAll();

    /// <summary>以商品代號查詢，區分大小寫（Ordinal）。</summary>
    bool TryGet(string productId, out Product product);
}
