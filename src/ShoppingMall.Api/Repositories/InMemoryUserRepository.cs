using System.Collections.Frozen;
using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

public interface IUserRepository
{
    /// <summary>以帳號查詢，區分大小寫（Ordinal）。</summary>
    bool TryGet(string username, out User user);
}

/// <summary>使用者資料啟動後不再變動，用唯讀的 FrozenDictionary。</summary>
public sealed class InMemoryUserRepository(IEnumerable<User> seed) : IUserRepository
{
    private readonly FrozenDictionary<string, User> _users =
        seed.ToFrozenDictionary(u => u.Username, StringComparer.Ordinal);

    public bool TryGet(string username, out User user) => _users.TryGetValue(username, out user!);
}
