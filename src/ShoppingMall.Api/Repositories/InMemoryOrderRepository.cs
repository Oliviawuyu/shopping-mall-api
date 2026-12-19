using System.Collections.Concurrent;
using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

/// <summary>
/// 記憶體訂單資料。訂單建立後不再修改，以 ConcurrentDictionary 存放即可安全地同時讀寫。
/// 簡化：「我的訂單清單」未實作，所以只建 orderId 索引。
/// </summary>
public sealed class InMemoryOrderRepository : IOrderRepository
{
    private readonly ConcurrentDictionary<string, Order> _orders = new(StringComparer.Ordinal);

    public bool TryAdd(Order order) => _orders.TryAdd(order.OrderId, order);

    public bool TryGet(string orderId, out Order order) => _orders.TryGetValue(orderId, out order!);
}
