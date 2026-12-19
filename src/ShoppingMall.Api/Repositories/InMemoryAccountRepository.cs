using System.Collections.Concurrent;
using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

public interface IAccountRepository
{
    bool TryGet(string username, out Account account);
}

/// <summary>記憶體帳戶資料。本類別不取鎖：讀寫 Balance 前呼叫端必須持有帳戶鎖。</summary>
public sealed class InMemoryAccountRepository : IAccountRepository
{
    private readonly ConcurrentDictionary<string, Account> _accounts;

    public InMemoryAccountRepository(IEnumerable<Account> seed)
    {
        _accounts = new ConcurrentDictionary<string, Account>(
            seed.Select(a => KeyValuePair.Create(a.Username, a)),
            StringComparer.Ordinal);
    }

    public bool TryGet(string username, out Account account) =>
        _accounts.TryGetValue(username, out account!);
}
