namespace ShoppingMall.Api.Domain;

public sealed class Account
{
    public required string Username { get; init; }

    // decimal 為 128 位元，讀寫不是原子操作：只能在帳戶鎖內讀寫。
    public decimal Balance { get; set; }
}
