using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ShoppingMall.Api.Domain;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Infrastructure.Security;
using ShoppingMall.Api.Repositories;
using ShoppingMall.Api.Services;
using ShoppingMall.Tests.Infrastructure;

namespace ShoppingMall.Tests;

/// <summary>
/// 併發測試用的資料：搶購商品 HOT（庫存 20）、充足庫存的 A／B、少量庫存的 C；
/// 100 個餘額充足的使用者 u00～u99，以及餘額只有 100,000 的 tight。
/// </summary>
public sealed class ConcurrencyFactory : ApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<IProductRepository>(new InMemoryProductRepository(
            [
                P("HOT", 30_000, 20),
                P("A", 1_000, 1_000_000),
                P("B", 1_000, 1_000_000),
                P("C", 100, 5),
            ]));
            s.AddSingleton<IAccountRepository>(new InMemoryAccountRepository(
                Enumerable.Range(0, 100).Select(i => new Account { Username = User(i), Balance = 100_000_000 })
                    .Append(new Account { Username = "tight", Balance = 100_000 })));
        });
    }

    public static string User(int i)
    {
        return $"u{i:D2}";
    }

    private static Product P(string id, decimal price, int stock)
    {
        return new Product
        {
            ProductId = id,
            Name = id,
            Series = "Test",
            Description = "",
            Price = price,
            Stock = stock,
            Status = ProductStatus.Active,
        };
    }
}

/// <summary>
/// 短時間大量交易下的正確性。
/// 直接呼叫 OrderService（不經 HTTP），不受限流影響，也讓大量請求「真的同時」進入加鎖區段：
/// 先全部取得 token，再用同一個起跑訊號一起送出建單。
/// </summary>
public sealed class ConcurrencyTests : IAsyncDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);   // 超過代表死結
    private static readonly RecipientRequest Recipient = new("王小明", "0912345678", "台北市中正區重慶南路一段122號");

    private readonly ConcurrencyFactory _factory = new();

    public ValueTask DisposeAsync()
    {
        return _factory.DisposeAsync();
    }

    private T Get<T>() where T : notnull
    {
        return _factory.Services.GetRequiredService<T>();
    }

    private OrderService NewService()
    {
        return _factory.Services.CreateScope().ServiceProvider.GetRequiredService<OrderService>();
    }

    private static List<OrderItemRequest?> Items(params (string Id, int Qty)[] items)
    {
        return items.Select(i => (OrderItemRequest?)new OrderItemRequest(i.Id, i.Qty)).ToList();
    }

    /// <summary>一張已經檢核、等著送出的訂單。</summary>
    private sealed record ReadyOrder(string User, CreateOrderRequest Request, string Key);

    /// <summary>先做 Step 2 檢核、拿到 token，並配一把新的 Idempotency-Key。這時還沒有下單，也不會扣庫存。</summary>
    private async Task<ReadyOrder> Prepare(string user, List<OrderItemRequest?> items)
    {
        var validated = await NewService().ValidateAsync(
            user, new ValidateOrderRequest(items, Recipient, ""), CancellationToken.None);
        var request = new CreateOrderRequest(items, Recipient, "", validated.ValidationToken);
        return new ReadyOrder(user, request, Guid.NewGuid().ToString());
    }

    /// <summary>
    /// 同時送出所有訂單：先讓每張訂單都在起跑線等待，再一起放行。
    /// 回傳每張的結果（成功的訂單或錯誤碼），順序與傳入的相同。
    /// </summary>
    private async Task<List<(CreateOrderResult? Ok, string? Error)>> SendTogether(List<ReadyOrder> orders)
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = new List<Task<(CreateOrderResult? Ok, string? Error)>>();
        foreach (var order in orders)
        {
            tasks.Add(Task.Run(() => SendAfterStart(order)));
        }

        start.SetResult();   // 鳴槍：所有等待中的訂單同時開始
        var results = await Task.WhenAll(tasks).WaitAsync(Timeout);
        return results.ToList();

        async Task<(CreateOrderResult? Ok, string? Error)> SendAfterStart(ReadyOrder order)
        {
            await start.Task;   // 在起跑線等待
            try
            {
                var result = await NewService().CreateAsync(order.User, order.Request, order.Key, CancellationToken.None);
                return (result, null);
            }
            catch (AppException e)
            {
                return (null, e.Code);
            }
        }
    }

    private (int Stock, decimal Balance) State(string productId, string user)
    {
        Get<IProductRepository>().TryGet(productId, out var p);
        Get<IAccountRepository>().TryGet(user, out var a);
        return (p.Stock, a.Balance);
    }

    [Fact]
    public async Task NoOversell_1000RequestsFor20Units_ExactlyTwentySucceed()
    {
        // 100 位使用者各送 10 張、每張買 1 件，共 1,000 個請求同時搶 20 件。
        // 數量要夠多：加鎖區段很短，請求太少時即使沒有加鎖也不容易剛好撞在一起
        const int n = 1000;
        var orders = new List<ReadyOrder>();
        for (var i = 0; i < n; i++)
        {
            var user = ConcurrencyFactory.User(i % 100);   // 輪流分給 u00～u99
            orders.Add(await Prepare(user, Items(("HOT", 1))));
        }

        var results = await SendTogether(orders);

        Assert.Equal(20, results.Count(r => r.Ok is not null));
        Assert.Equal(n - 20, results.Count(r => r.Error == ErrorCodes.OutOfStock));
        Get<IProductRepository>().TryGet("HOT", out var hot);
        Assert.Equal(0, hot.Stock);

        // 每位使用者被扣的金額 = 他成功的張數 × 30,000（失敗的完全沒扣）
        for (var u = 0; u < 100; u++)
        {
            var paidOrders = results.Where((r, i) => i % 100 == u && r.Ok is not null).Count();
            Assert.Equal(100_000_000 - paidOrders * 30_000m, State("HOT", ConcurrencyFactory.User(u)).Balance);
        }
        Assert.Equal(0, Get<KeyedLock>().Count);   // 鎖全部釋放並移除
    }

    [Fact]
    public async Task NoDoubleSpend_OneAccountTenOrders_BalanceNeverNegative()
    {
        // tight 餘額 100,000；每張 30,000。各自檢核時都會通過，同時建單只能成功 3 張
        var orders = new List<ReadyOrder>();
        for (var i = 0; i < 10; i++)
        {
            orders.Add(await Prepare("tight", Items(("A", 30))));
        }

        var results = await SendTogether(orders);

        Assert.Equal(3, results.Count(r => r.Ok is not null));
        Assert.Equal(7, results.Count(r => r.Error == ErrorCodes.InsufficientBalance));
        Assert.Equal((1_000_000 - 90, 10_000m), State("A", "tight"));
        Assert.Equal(
            [70_000m, 40_000m, 10_000m],
            results.Where(r => r.Ok is not null).Select(r => r.Ok!.Order.RemainingBalance!.Value).OrderDescending());
    }

    [Fact]
    public async Task NoDoubleSpend_OneAccountDifferentProducts_EveryOrderIsCharged()
    {
        // 同一個帳戶同時買「不同」商品：兩張訂單沒有共用商品鎖，只靠帳戶鎖保護餘額。
        // 若沒有帳戶鎖，兩張會讀到相同的餘額，後寫的蓋掉先寫的，少扣一筆錢
        const int n = 1000;
        var before = State("A", "u00").Balance;
        var orders = new List<ReadyOrder>();
        for (var i = 0; i < n; i++)
        {
            var productId = i % 2 == 0 ? "A" : "B";   // 一半買 A、一半買 B
            orders.Add(await Prepare("u00", Items((productId, 1))));
        }

        var results = await SendTogether(orders);

        Assert.All(results, r => Assert.NotNull(r.Ok));
        Assert.Equal(before - results.Sum(r => r.Ok!.Order.TotalAmount), State("A", "u00").Balance);
    }

    [Fact]
    public async Task SameIdempotencyKey_SentTwentyTimesAtOnce_CreatesExactlyOneOrder()
    {
        // 只準備一張訂單，重複送 20 次，所以 Key 都相同
        var order = await Prepare("u00", Items(("A", 2)));
        var orders = new List<ReadyOrder>();
        for (var i = 0; i < 20; i++)
        {
            orders.Add(order);
        }

        var results = await SendTogether(orders);

        Assert.All(results, r => Assert.NotNull(r.Ok));
        Assert.Single(results.Select(r => r.Ok!.Order.OrderId).Distinct());
        Assert.Equal(1, results.Count(r => !r.Ok!.Replayed));
        Assert.Equal((1_000_000 - 2, 100_000_000m - 2_000), State("A", "u00"));
    }

    [Fact]
    public async Task NoDeadlock_WhenOrdersLockProductsInOppositeOrder()
    {
        // 一半的訂單明細是 [A, B]，另一半是 [B, A]。若照明細順序加鎖，會互相等待而死結；
        // 排序後一律先 A 再 B，所以 15 秒內一定完成
        const int n = 200;
        var orders = new List<ReadyOrder>();
        for (var i = 0; i < n; i++)
        {
            var items = i % 2 == 0 ? Items(("A", 1), ("B", 1)) : Items(("B", 1), ("A", 1));
            orders.Add(await Prepare(ConcurrencyFactory.User(i % 100), items));
        }

        var results = await SendTogether(orders);

        Assert.All(results, r => Assert.NotNull(r.Ok));
        Assert.Equal(n, results.Select(r => r.Ok!.Order.OrderId).Distinct().Count());   // 訂單編號不重複
        Assert.Equal(1_000_000 - n, State("A", "u00").Stock);
        Assert.Equal(1_000_000 - n, State("B", "u00").Stock);
        Assert.Equal(0, Get<KeyedLock>().Count);
    }

    [Fact]
    public async Task DuplicateProductInRequest_DoesNotDeadlockItself()
    {
        // 正常流程拿不到「明細重複」的 token（validate 會擋），這裡直接簽發一張，模擬被偽造或繞過的請求。
        // 若加鎖前沒有去重，同一請求會等待自己已持有的鎖（SemaphoreSlim 不可重入）→ 永遠卡住
        var tokens = Get<ValidationTokenService>();
        var line = new ValidatedLine("A", "A", 1, 1_000);
        var (token, _) = tokens.Issue("u00", [line, line]);
        var req = new CreateOrderRequest(Items(("A", 1), ("A", 1)), Recipient, "", token);

        var e = await Assert.ThrowsAsync<BusinessException>(() =>
            NewService().CreateAsync("u00", req, Guid.NewGuid().ToString(), CancellationToken.None).WaitAsync(Timeout));

        Assert.Equal(ErrorCodes.DuplicateProduct, e.Code);
        Assert.Equal(1_000_000, State("A", "u00").Stock);
        Assert.Equal(0, Get<KeyedLock>().Count);
    }

    [Fact]
    public async Task AllOrNothing_UnderContention_PartialOrdersNeverHappen()
    {
        // C 只有 5 件。20 張訂單各買 A×1 + C×1：成功 5 張；失敗的 15 張連 A 也不能扣
        var orders = new List<ReadyOrder>();
        for (var i = 0; i < 20; i++)
        {
            orders.Add(await Prepare(ConcurrencyFactory.User(i), Items(("A", 1), ("C", 1))));
        }

        var results = await SendTogether(orders);

        Assert.Equal(5, results.Count(r => r.Ok is not null));
        Assert.Equal(0, State("C", "u00").Stock);
        Assert.Equal(1_000_000 - 5, State("A", "u00").Stock);   // A 也只扣了 5 次
    }

    [Fact]
    public async Task CancelledWhileWaitingForLock_LeavesNoTrace()
    {
        // 先拿住 tight 的帳戶鎖，讓建單只能排隊；排隊中取消 → 不扣任何東西、鎖也不殘留
        var order = await Prepare("tight", Items(("A", 1)));
        using var cts = new CancellationTokenSource();

        await using (await Get<KeyedLock>().AcquireAsync(AccountService.LockKey("tight")))
        {
            var pending = NewService().CreateAsync(order.User, order.Request, order.Key, cts.Token);
            await cts.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(Timeout));
        }

        Assert.Equal((1_000_000, 100_000m), State("A", "tight"));
        Assert.Equal(0, Get<KeyedLock>().Count);
    }

    [Fact]
    public void OrderIdGenerator_IsUniqueUnderParallelCalls()
    {
        var gen = new OrderIdGenerator();
        var now = DateTimeOffset.UtcNow;
        var ids = new System.Collections.Concurrent.ConcurrentBag<string>();

        Parallel.For(0, 10_000, _ => ids.Add(gen.Next(now)));

        Assert.Equal(10_000, ids.Distinct().Count());
    }
}
