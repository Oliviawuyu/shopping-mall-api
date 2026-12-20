using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Infrastructure.Security;
using ShoppingMall.Api.Repositories;

namespace ShoppingMall.Api.Services;

public sealed class AccountService
{
    private readonly IAccountRepository _accounts;
    private readonly KeyedLock _locks;

    public AccountService(IAccountRepository accounts, KeyedLock locks)
    {
        _accounts = accounts;
        _locks = locks;
    }

    public static string LockKey(string username)
    {
        return $"account:{username}";
    }

    /// <summary>
    /// Balance 是 decimal（128 位元，讀寫不是原子操作），
    /// 下單時可能正在被修改，所以讀取時也短暫取得帳戶鎖，避免讀到寫一半的值。
    /// </summary>
    public async Task<AccountResponse> GetAsync(string username, CancellationToken ct)
    {
        if (!_accounts.TryGet(username, out var account))
            throw new NotFoundException(ErrorCodes.NotFound);

        decimal balance;
        await using (await _locks.AcquireAsync(LockKey(username), ct))
        {
            balance = account.Balance;
        }
        return new AccountResponse(username, balance, "TWD");
    }
}
