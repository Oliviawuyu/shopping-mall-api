using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

public interface IProductRepository
{
    /// <summary>
    /// 取得一頁商品，依固定順序（Seed 資料的順序：iPhone → Watch → MacBook → iPad → AirPods → Mac）。
    /// 分頁由 Repository 負責：改用資料庫時只查那一頁，不會撈出全部，呼叫端也不用改。
    /// </summary>
    /// <param name="totalItems">商品總數，用來計算總頁數。</param>
    IReadOnlyList<Product> GetPage(int page, int pageSize, out int totalItems);

    /// <summary>以商品代號查詢，區分大小寫（Ordinal）。</summary>
    bool TryGet(string productId, out Product product);
}
