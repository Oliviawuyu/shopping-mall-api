using System.Collections.Frozen;
using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

/// <summary>使用者資料啟動後不再變動，用唯讀的 FrozenDictionary。</summary>
public sealed class InMemoryUserRepository : IUserRepository
{
    private readonly FrozenDictionary<string, User> _users;

    public InMemoryUserRepository(IEnumerable<User> seed)
    {
        _users = seed.ToFrozenDictionary(u => u.Username, StringComparer.Ordinal);
    }

    public bool TryGet(string username, out User user)
    {
        return _users.TryGetValue(username, out user!);
    }
}
