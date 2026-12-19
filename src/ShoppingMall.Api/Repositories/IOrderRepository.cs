using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

public interface IOrderRepository
{
    /// <summary>新增訂單；編號重複時回傳 false（不覆蓋）。</summary>
    bool TryAdd(Order order);

    bool TryGet(string orderId, out Order order);
}
