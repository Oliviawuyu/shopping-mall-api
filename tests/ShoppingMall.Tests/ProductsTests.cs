using System.Net.Http.Json;
using System.Text.Json;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Tests.Infrastructure;

namespace ShoppingMall.Tests;

/// <summary>商品清單分頁（27 個商品，每頁預設 9 個）。</summary>
public sealed class ProductsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record ProductDto(string ProductId, string Name, string Series, decimal Price, int Stock, string Status);
    private sealed record PageDto(List<ProductDto> Items, int Page, int PageSize, int TotalItems, int TotalPages);

    private async Task<PageDto> GetPage(string query = "")
    {
        return (await factory.CreateAuthenticatedClient().GetData<PageDto>($"/api/products{query}"))!;
    }

    [Fact]
    public async Task Default_ReturnsFirstNineProducts_WithPagingInfo()
    {
        var page = await GetPage();

        Assert.Equal((1, 9, 27, 3), (page.Page, page.PageSize, page.TotalItems, page.TotalPages));
        Assert.Equal(9, page.Items.Count);
        Assert.Equal("IP16P-256-BLK", page.Items[0].ProductId);   // 固定順序：iPhone 在最前面
    }

    [Fact]
    public async Task ThreePages_CoverAllProducts_InStableOrder_WithoutOverlap()
    {
        var ids = new List<string>();
        for (var p = 1; p <= 3; p++)
            ids.AddRange((await GetPage($"?page={p}")).Items.Select(i => i.ProductId));

        Assert.Equal(27, ids.Count);
        Assert.Equal(27, ids.Distinct().Count());
        Assert.Equal(ids, (await GetPage("?pageSize=50")).Items.Select(i => i.ProductId));   // 和一次全拿的順序相同
    }

    [Theory]
    [InlineData("?page=0", 1, 9)]               // 小於 1 → 1
    [InlineData("?page=-5", 1, 9)]
    [InlineData("?pageSize=0", 1, 9)]           // 小於 1 → 預設 9
    [InlineData("?pageSize=1000", 1, 50)]       // 超過上限 → 50
    [InlineData("?page=2&pageSize=10", 2, 10)]
    public async Task OutOfRangeParameters_AreAdjusted(string query, int expectedPage, int expectedPageSize)
    {
        var page = await GetPage(query);
        Assert.Equal((expectedPage, expectedPageSize), (page.Page, page.PageSize));
    }

    [Theory]
    [InlineData("?page=4")]
    [InlineData("?page=2147483647")]   // 很大的頁碼：計算要跳過幾筆時不能溢位
    public async Task PageBeyondTheEnd_ReturnsEmptyItems(string query)
    {
        var page = await GetPage(query);
        Assert.Empty(page.Items);
        Assert.Equal(27, page.TotalItems);
    }

    [Theory]
    [InlineData("?page=abc", "page")]
    [InlineData("?page=1.5", "page")]
    [InlineData("?pageSize=99999999999", "pageSize")]   // 超過 int 範圍
    public async Task NonIntegerParameters_Return400(string query, string field)
    {
        var res = await factory.CreateAuthenticatedClient().GetAsync($"/api/products{query}");
        var problem = await ResponseAssert.IsError(res, 400, ErrorCodes.ValidationFailed);
        Assert.Contains(problem.Errors, e => e.Field == field);
    }

    [Fact]
    public async Task Items_HaveNoDescription_AndShowStatus()
    {
        var res = await factory.CreateAuthenticatedClient().GetAsync("/api/products?pageSize=50");
        Assert.DoesNotContain("description", await res.Content.ReadAsStringAsync());

        var items = (await res.ReadData<PageDto>()).Items;
        Assert.Equal("DISCONTINUED", items.Single(p => p.ProductId == "IP13-128-OLD").Status);
        Assert.Equal(0, items.Single(p => p.ProductId == "MBP14-M4M-SBK").Stock);   // 缺貨但仍在販售
        Assert.Equal(27, items.Count);
    }
}
