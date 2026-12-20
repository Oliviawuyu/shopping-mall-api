using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

public interface IOrderRepository
{
    /// <summary>新增訂單；編號重複時回傳 false（不覆蓋）。</summary>
    bool TryAdd(Order order);

    bool TryGet(string orderId, out Order order);

    /// <summary>取得某位使用者的一頁訂單，由新到舊；沒有訂單時回傳空清單。</summary>
    /// <param name="totalItems">這位使用者的訂單總數，用來計算總頁數。</param>
    IReadOnlyList<Order> GetPageByUser(string username, int page, int pageSize, out int totalItems);
}
