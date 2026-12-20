using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

public interface IOrderRepository
{
    /// <summary>新增訂單；編號重複時回傳 false（不覆蓋）。</summary>
    bool TryAdd(Order order);

    bool TryGet(string orderId, out Order order);

    /// <summary>某位使用者的所有訂單，由舊到新；沒有訂單時回傳空清單。</summary>
    IReadOnlyList<Order> GetByUser(string username);
}
