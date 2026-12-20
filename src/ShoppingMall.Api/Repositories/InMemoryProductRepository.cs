using System.Collections.Concurrent;
using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

/// <summary>
/// 記憶體商品資料。本類別不取鎖：加鎖由呼叫端負責。
/// 字典使用 Ordinal 比較，大小寫不同的代號視為不存在，避免兩把鎖保護同一庫存。
/// </summary>
public sealed class InMemoryProductRepository : IProductRepository
{
    private readonly ConcurrentDictionary<string, Product> _products;

    // 顯示順序：商品種類在執行期間不會增減（只有價格、庫存會變），所以啟動時固定下來即可。
    // 順序固定，分頁時才不會漏看或重複看到同一個商品。
    private readonly IReadOnlyList<Product> _ordered;

    public InMemoryProductRepository(IEnumerable<Product> seed)
    {
        _ordered = seed.ToArray();
        _products = new ConcurrentDictionary<string, Product>(
            _ordered.Select(p => KeyValuePair.Create(p.ProductId, p)),
            StringComparer.Ordinal);
    }

    public IReadOnlyList<Product> GetPage(int page, int pageSize, out int totalItems)
    {
        totalItems = _ordered.Count;
        return Paging.TakePage(_ordered, page, pageSize);
    }

    public bool TryGet(string productId, out Product product)
    {
        return _products.TryGetValue(productId, out product!);
    }
}
