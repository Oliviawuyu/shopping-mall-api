using System.Net;
using System.Net.Http.Json;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Tests.Infrastructure;
using static ShoppingMall.Tests.Infrastructure.OrderClient;

namespace ShoppingMall.Tests;

/// <summary>限流調成每分鐘 3 次，方便觸發。</summary>
public sealed class LowRateLimitFactory : ApiFactory
{
    protected override int RateLimitPerMinute
    {
        get { return 3; }
    }
}

/// <summary>簡化版限流：只限制登入（依 IP），超過回統一格式 429 + Retry-After。</summary>
public sealed class RateLimitTests : IAsyncDisposable
{
    // 每個測試各自一個應用程式，計數不會互相影響
    private readonly LowRateLimitFactory _factory = new();

    public ValueTask DisposeAsync()
    {
        return _factory.DisposeAsync();
    }

    [Fact]
    public async Task Login_FourthAttemptWithinAMinute_Returns429_WithRetryAfter()
    {
        var client = _factory.CreateClient();
        for (var i = 0; i < 3; i++)
        {
            var ok = await client.PostAsJsonAsync("/api/auth/login", new { username = "ghost", password = "wrong" });
            Assert.Equal(HttpStatusCode.Unauthorized, ok.StatusCode);   // 帳密錯誤，但還沒被限流
        }

        var res = await client.PostAsJsonAsync("/api/auth/login", new { username = "demo", password = "Mall-demo-7391" });

        await ResponseAssert.IsError(res, 429, ErrorCodes.TooManyRequests);
        var retryAfter = int.Parse(res.Headers.GetValues("Retry-After").Single());
        Assert.InRange(retryAfter, 1, 60);
    }

    [Fact]
    public async Task OtherEndpoints_AreNotLimited()
    {
        // 上限是 3 次，這裡各打 10 次都不會被擋（交易限流未實作）
        var demo = _factory.CreateAuthenticatedClient("demo");
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await demo.Validate(Order(("IP15-128-PNK", 1)))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await demo.GetAsync("/api/products")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await demo.GetAsync("/api/account")).StatusCode);
        }
    }
}
