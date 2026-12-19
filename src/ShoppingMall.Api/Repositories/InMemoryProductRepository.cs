using System.Collections.Concurrent;
using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

public interface IProductRepository
{
    IReadOnlyList<Product> GetAll();

    /// <summary>以商品代號查詢，區分大小寫（Ordinal）。</summary>
    bool TryGet(string productId, out Product product);
}

/// <summary>
/// 記憶體商品資料。本類別不取鎖：加鎖由呼叫端負責。
/// 字典使用 Ordinal 比較，大小寫不同的代號視為不存在，避免兩把鎖保護同一庫存。
/// </summary>
public sealed class InMemoryProductRepository : IProductRepository
{
    private readonly ConcurrentDictionary<string, Product> _products;

    public InMemoryProductRepository(IEnumerable<Product> seed)
    {
        _products = new ConcurrentDictionary<string, Product>(
            seed.Select(p => KeyValuePair.Create(p.ProductId, p)),
            StringComparer.Ordinal);
    }

    public IReadOnlyList<Product> GetAll() =>
        _products.Values.OrderBy(p => p.ProductId, StringComparer.Ordinal).ToList();

    public bool TryGet(string productId, out Product product) =>
        _products.TryGetValue(productId, out product!);
}
