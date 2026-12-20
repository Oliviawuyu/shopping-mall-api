using System.Collections.Concurrent;
using System.Collections.Immutable;
using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

/// <summary>
/// 記憶體訂單資料。訂單建立後不再修改，以 ConcurrentDictionary 存放即可安全地同時讀寫。
/// 建兩份索引：用編號查一張訂單、用帳號查「我的訂單」，兩種查詢都不必掃過所有人的訂單。
/// 帳號索引用 ImmutableList（不可變清單）：新增訂單時是換成一份新清單，
/// 所以別人正在讀的那份不會被改到。一般的 List 邊讀邊寫會拋例外。
/// </summary>
public sealed class InMemoryOrderRepository : IOrderRepository
{
    private readonly ConcurrentDictionary<string, Order> _orders = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, ImmutableList<Order>> _byUser = new(StringComparer.Ordinal);

    public bool TryAdd(Order order)
    {
        if (!_orders.TryAdd(order.OrderId, order)) return false;

        // 找這個人的訂單清單：沒有就執行 CreateList，有就執行 AddToList
        _byUser.AddOrUpdate(order.Username, CreateList, AddToList);
        return true;

        // 還沒有清單：建立一份新的，裡面只有這筆訂單
        ImmutableList<Order> CreateList(string username)
        {
            return [order];
        }

        // 已經有清單：回傳「原清單＋這筆訂單」
        ImmutableList<Order> AddToList(string username, ImmutableList<Order> list)
        {
            return list.Add(order);
        }
    }

    public bool TryGet(string orderId, out Order order)
    {
        return _orders.TryGetValue(orderId, out order!);
    }

    public IReadOnlyList<Order> GetPageByUser(string username, int page, int pageSize, out int totalItems)
    {
        if (!_byUser.TryGetValue(username, out var list))
        {
            totalItems = 0;
            return [];
        }

        totalItems = list.Count;
        return Paging.TakePage(list.Reverse(), page, pageSize);   // 存放時由舊到新，反過來就是由新到舊
    }
}
