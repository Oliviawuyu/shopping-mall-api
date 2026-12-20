using System.Net.Http.Json;
using System.Text.Json;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Tests.Infrastructure;
using static ShoppingMall.Tests.Infrastructure.OrderClient;

namespace ShoppingMall.Tests;

/// <summary>我的訂單清單。每個測試各自一個應用程式，訂單互不影響。</summary>
public sealed class OrderListTests : IAsyncDisposable
{
    private const string Cheap = "AP4-ANC";   // 5,990，庫存 200

    private readonly ApiFactory _factory = new();
    private readonly HttpClient _demo;

    public OrderListTests()
    {
        _demo = _factory.CreateAuthenticatedClient("demo");
    }

    public ValueTask DisposeAsync()
    {
        return _factory.DisposeAsync();
    }

    private sealed record ItemDto(string OrderId, DateTime CreatedAt, int TotalQuantity, decimal TotalAmount, string Status, RecipientReq Recipient);
    private sealed record PageDto(List<ItemDto> Items, int Page, int PageSize, int TotalItems, int TotalPages);

    private static async Task<PageDto> GetPage(HttpClient client, string query = "")
    {
        return (await client.GetData<PageDto>($"/api/orders{query}"))!;
    }

    [Fact]
    public async Task NoOrders_ReturnsEmptyPage()
    {
        var page = await GetPage(_demo);
        Assert.Empty(page.Items);
        Assert.Equal((1, 10, 0, 1), (page.Page, page.PageSize, page.TotalItems, page.TotalPages));
    }

    [Fact]
    public async Task Orders_AreNewestFirst_AndPaged()
    {
        var placed = new List<string>();
        for (var i = 0; i < 12; i++)
            placed.Add((await _demo.PlaceOk(Order((Cheap, 1)))).OrderId);
        placed.Reverse();

        var first = await GetPage(_demo);
        var second = await GetPage(_demo, "?page=2");

        Assert.Equal((12, 2), (first.TotalItems, first.TotalPages));
        Assert.Equal(placed, first.Items.Concat(second.Items).Select(i => i.OrderId));
        Assert.Equal(10, first.Items.Count);
    }

    [Fact]
    public async Task Item_ShowsTotalsAndRecipient()
    {
        var order = await _demo.PlaceOk(Order((Cheap, 2), ("IP15-128-PNK", 1)));

        var res = await _demo.GetAsync("/api/orders");
        var item = Assert.Single((await res.ReadData<PageDto>()).Items);

        Assert.Equal(new ItemDto(order.OrderId, order.CreatedAt, 3, 36_880, "CREATED", Recipient), item);
        Assert.Equal("no-store", res.Headers.CacheControl?.ToString());   // 含個資，瀏覽器不可快取
    }

    [Fact]
    public async Task OnlyOwnOrders_AreVisible()
    {
        await _demo.PlaceOk(Order((Cheap, 1)));
        Assert.Empty((await GetPage(_factory.CreateAuthenticatedClient("poor"))).Items);
        // 就算在網址指定別人的帳號也沒有用：使用者只看 token
        Assert.Empty((await GetPage(_factory.CreateAuthenticatedClient("poor"), "?username=demo")).Items);
    }

    [Fact]
    public async Task ReadingWhileOrdering_NeverFails_AndNothingIsLost()
    {
        var ordering = Enumerable.Range(0, 30).Select(_ => _demo.PlaceOk(Order((Cheap, 1)))).ToList();
        var reading = Enumerable.Range(0, 60).Select(_ => GetPage(_demo)).ToList();
        await Task.WhenAll(ordering);
        await Task.WhenAll(reading);

        var all = await GetPage(_demo, "?pageSize=50");
        Assert.Equal(
            ordering.Select(t => t.Result.OrderId).Order(StringComparer.Ordinal),
            all.Items.Select(i => i.OrderId).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task WithoutLogin_Returns401()
    {
        await ResponseAssert.IsError(await _factory.CreateClient().GetAsync("/api/orders"), 401, ErrorCodes.Unauthorized);
    }
}
