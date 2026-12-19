using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Repositories;
using ShoppingMall.Tests.Infrastructure;
using static ShoppingMall.Tests.Infrastructure.OrderClient;

namespace ShoppingMall.Tests;

/// <summary>
/// 檢核 → 建單 → 查詢（透過 HTTP 的整合測試）。
/// 每個測試各自一個應用程式（xUnit 每個測試會建立新的類別實例），庫存與餘額互不影響。
/// </summary>
public sealed class OrderApiTests : IAsyncDisposable
{
    private const string Blk = "IP16P-256-BLK";   // 36,900，庫存 50
    private const string Pnk = "IP15-128-PNK";    // 24,900，庫存 100
    private const string Tit = "IP16PM-1T-TIT";   // 54,900，庫存 20
    private const string Old = "IP13-128-OLD";    // 停售

    private readonly ApiFactory _factory = new();
    private readonly HttpClient _demo;

    public OrderApiTests() => _demo = _factory.CreateAuthenticatedClient("demo");

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    // ───────────── 正常流程

    [Fact]
    public async Task Validate_ReturnsSummary_WithServerPrices_AndToken()
    {
        var v = await _demo.ValidateOk(Order((Blk, 2), (Pnk, 1)));

        Assert.Equal(
            [new LineDto(Blk, "iPhone 16 Pro 256GB 黑色", 2, 36900, 73800), new LineDto(Pnk, "iPhone 15 128GB 粉紅", 1, 24900, 24900)],
            v.Summary.Items);
        Assert.Equal(98700, v.Summary.TotalAmount);
        Assert.Equal("TWD", v.Summary.Currency);
        Assert.Equal(1_000_000, v.Summary.AvailableBalance);
        Assert.Equal(Recipient, v.Summary.Recipient);
        Assert.False(string.IsNullOrEmpty(v.ValidationToken));
        Assert.InRange(v.ExpiresAt - DateTime.UtcNow, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5));

        // 檢核不扣任何東西
        Assert.Equal(1_000_000, await _demo.Balance());
        Assert.Equal(50, await _demo.Stock(Blk));
    }

    [Fact]
    public async Task Create_Returns201_DeductsStockAndBalance_AndOrderCanBeRead()
    {
        var res = await _demo.Create(
            Order((Blk, 2), (Pnk, 1)) with { ValidationToken = (await _demo.ValidateOk(Order((Blk, 2), (Pnk, 1)))).ValidationToken },
            Guid.NewGuid().ToString());

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var order = (await res.Content.ReadFromJsonAsync<OrderDto>(Json))!;
        Assert.Matches(@"^ORD-\d{8}-\d{6}$", order.OrderId);
        Assert.Equal("CREATED", order.Status);
        Assert.Equal(98700, order.TotalAmount);
        Assert.Equal(901_300, order.RemainingBalance);
        Assert.Equal($"/api/orders/{order.OrderId}", res.Headers.Location?.AbsolutePath);
        Assert.False(res.Headers.Contains("Idempotent-Replayed"));

        Assert.Equal(901_300, await _demo.Balance());
        Assert.Equal(48, await _demo.Stock(Blk));
        Assert.Equal(99, await _demo.Stock(Pnk));

        // 訂單詳細：內容相同，但不含 remainingBalance
        var detail = await _demo.GetAsync($"/api/orders/{order.OrderId}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.Equal("no-store", detail.Headers.CacheControl?.ToString());
        var raw = await detail.Content.ReadAsStringAsync();
        Assert.DoesNotContain("remainingBalance", raw);
        Assert.Equivalent(order with { RemainingBalance = null }, JsonSerializer.Deserialize<OrderDto>(raw, Json), strict: true);
    }

    [Fact]
    public async Task Create_TrimsRecipient_AndStripsControlCharsFromRemark()
    {
        var req = Order((Pnk, 1)) with
        {
            Recipient = new RecipientReq("  王小明 ", " 0912345678 ", " 台北市中正區重慶南路一段122號  "),
            Remark = "  請\n下午\t送達  ",
        };
        var order = await _demo.PlaceOk(req);

        Assert.Equal(Recipient, order.Recipient);
        Assert.Equal("請下午送達", order.Remark);
    }

    // ───────────── 冪等

    [Fact]
    public async Task SameKey_SameContent_ReturnsOriginalOrder_WithReplayHeader_AndChargesOnce()
    {
        var key = Guid.NewGuid().ToString();
        var req = Order((Blk, 1));
        var first = await _demo.PlaceOk(req, key);

        // 重新檢核後 token 不同，但購買內容相同 → 仍視為同一筆；Key 大小寫不同也是同一把
        var again = req with { ValidationToken = (await _demo.ValidateOk(req)).ValidationToken };
        var res = await _demo.Create(again, key.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        Assert.Equal("true", res.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equivalent(first, await res.Content.ReadFromJsonAsync<OrderDto>(Json), strict: true);
        Assert.Equal(1_000_000 - 36900, await _demo.Balance());
        Assert.Equal(49, await _demo.Stock(Blk));
    }

    [Fact]
    public async Task SameKey_DifferentContent_Returns409_AndChangesNothing()
    {
        var key = Guid.NewGuid().ToString();
        await _demo.PlaceOk(Order((Blk, 1)), key);

        var other = Order((Blk, 2));
        var res = await _demo.Create(other with { ValidationToken = (await _demo.ValidateOk(other)).ValidationToken }, key);

        await ProblemAssert.IsProblem(res, 409, ErrorCodes.IdempotencyConflict);
        Assert.Equal(49, await _demo.Stock(Blk));
    }

    [Fact]
    public async Task SameKey_IsScopedPerUser()
    {
        var key = Guid.NewGuid().ToString();
        await _demo.PlaceOk(Order((Pnk, 1)), key);

        // 另一個使用者用同一把 Key、同樣內容：若 Key 是全域的，這裡會拿到 demo 的訂單（201 重播，洩漏他人資料）。
        // 以「使用者 + Key」為範圍時，這是 poor 的新請求，因為沒有 token 而回 422
        var res = await _factory.CreateAuthenticatedClient("poor").Create(Order((Pnk, 1)), key);

        await ProblemAssert.IsProblem(res, 422, ErrorCodes.ValidationExpired);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("{3f2a9c0e-1b7d-4e00-9a1b-000000000000}")]   // 不是 8-4-4-4-12 純格式
    [InlineData("3f2a9c0e1b7d4e009a1b000000000000")]
    public async Task Create_WithInvalidIdempotencyKey_Returns400_EvenWhenBodyIsAlsoInvalid(string? key)
    {
        var msg = new HttpRequestMessage(HttpMethod.Post, OrdersUrl)
        {
            Content = new StringContent("{ not json", System.Text.Encoding.UTF8, "application/json"),
        };
        if (key is not null) msg.Headers.TryAddWithoutValidation("Idempotency-Key", key);

        await ProblemAssert.IsProblem(await _demo.SendAsync(msg), 400, ErrorCodes.IdempotencyKeyInvalid);
    }

    [Fact]
    public async Task FailedCreate_IsNotRecorded_SoSameKeyCanBeReusedAfterFix()
    {
        var key = Guid.NewGuid().ToString();
        var res = await _demo.Create(Order((Blk, 1)), key);   // 沒有 token
        await ProblemAssert.IsProblem(res, 422, ErrorCodes.ValidationExpired);

        var order = await _demo.PlaceOk(Order((Blk, 1)), key);   // PlaceOk 斷言 201 且不是重播
        Assert.Equal(1_000_000 - 36900, order.RemainingBalance);
    }

    // ───────────── validationToken

    [Fact]
    public async Task Create_WithTokenForDifferentItems_ReturnsValidationExpired()
    {
        var token = (await _demo.ValidateOk(Order((Blk, 1)))).ValidationToken;
        var res = await _demo.Create(Order((Blk, 3)) with { ValidationToken = token }, Guid.NewGuid().ToString());

        await ProblemAssert.IsProblem(res, 422, ErrorCodes.ValidationExpired);
        Assert.Equal(50, await _demo.Stock(Blk));
    }

    [Fact]
    public async Task Create_WithAnotherUsersToken_ReturnsValidationExpired()
    {
        var token = (await _demo.ValidateOk(Order((Pnk, 1)))).ValidationToken;
        var res = await _factory.CreateAuthenticatedClient("poor")
            .Create(Order((Pnk, 1)) with { ValidationToken = token }, Guid.NewGuid().ToString());

        await ProblemAssert.IsProblem(res, 422, ErrorCodes.ValidationExpired);
    }

    [Fact]
    public async Task Create_WithTamperedToken_ReturnsValidationExpired()
    {
        var token = (await _demo.ValidateOk(Order((Blk, 1)))).ValidationToken;
        var tampered = token[..5] + (token[5] == 'A' ? 'B' : 'A') + token[6..];
        var res = await _demo.Create(Order((Blk, 1)) with { ValidationToken = tampered }, Guid.NewGuid().ToString());

        await ProblemAssert.IsProblem(res, 422, ErrorCodes.ValidationExpired);
    }

    [Fact]
    public async Task Create_WhenPriceChangedAfterValidate_ReturnsValidationExpired_AndChangesNothing()
    {
        var req = Order((Blk, 1));
        var token = (await _demo.ValidateOk(req)).ValidationToken;

        // 作業沒有後台，直接改 Repository 模擬漲價
        var products = _factory.Services.GetRequiredService<IProductRepository>();
        products.TryGet(Blk, out var product);
        product.Price = 39900;

        var res = await _demo.Create(req with { ValidationToken = token }, Guid.NewGuid().ToString());

        await ProblemAssert.IsProblem(res, 422, ErrorCodes.ValidationExpired);
        Assert.Equal(1_000_000, await _demo.Balance());
        Assert.Equal(50, await _demo.Stock(Blk));
    }

    // ───────────── 業務檢核（8 項）

    [Fact]
    public async Task Validate_ReportsAllErrors_WithFieldPaths()
    {
        var req = new OrderReq(
            [
                new ItemReq(Old, 1),               // 停售
                new ItemReq("ip16p-256-blk", 0),   // 大小寫不同 = 不存在；數量 0
                new ItemReq(Tit, 21),              // 庫存只有 20
                new ItemReq(Tit, 1),               // 重複
                new ItemReq(null, 1),              // 缺少代號
            ],
            new RecipientReq("", "123", "台北"));

        var p = await ProblemAssert.IsProblem(await _demo.Validate(req), 422, ErrorCodes.OrderValidationFailed);

        Assert.Equal(
            [
                ("items[0].productId", ErrorCodes.ProductUnavailable),
                ("items[1].productId", ErrorCodes.ProductNotFound),
                ("items[1].quantity", ErrorCodes.InvalidQuantity),
                ("items[2].quantity", ErrorCodes.OutOfStock),
                ("items[3].productId", ErrorCodes.DuplicateProduct),
                ("items[4].productId", ErrorCodes.ProductNotFound),
                ("recipient.name", ErrorCodes.InvalidRecipient),
                ("recipient.phone", ErrorCodes.InvalidRecipient),
                ("recipient.address", ErrorCodes.InvalidRecipient),
            ],
            p.Errors.Select(e => (e.Field!, e.Code)).ToList());
        Assert.Equal("庫存不足，剩餘 20 件", p.Errors[3].Message);
        Assert.Equal("有 9 個項目未通過檢核", p.Detail);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public async Task Validate_WithZeroOrTooManyItems_ReturnsOnlyInvalidItems(int count)
    {
        var req = new OrderReq(
            Enumerable.Range(0, count).Select(i => new ItemReq($"X{i}", 0)).ToList(),
            new RecipientReq("", "", ""));

        var p = await ProblemAssert.IsProblem(await _demo.Validate(req), 422, ErrorCodes.InvalidItems);
        Assert.Equal([new ProblemError("items", ErrorCodes.InvalidItems, "訂單明細需為 1～10 列")], p.Errors);
    }

    [Fact]
    public async Task Validate_InsufficientBalance_HasNoField()
    {
        var poor = _factory.CreateAuthenticatedClient("poor");   // 餘額 1,000
        var p = await ProblemAssert.IsProblem(await poor.Validate(Order((Pnk, 1))), 422, ErrorCodes.InsufficientBalance);

        Assert.Equal([new ProblemError(null, ErrorCodes.InsufficientBalance, "帳戶餘額不足")], p.Errors);
    }

    [Fact]
    public async Task Validate_SkipsBalanceCheck_WhenAnyLineIsInvalid()
    {
        var poor = _factory.CreateAuthenticatedClient("poor");
        var p = await ProblemAssert.IsProblem(await poor.Validate(Order((Pnk, 1), (Old, 1))), 422, ErrorCodes.ProductUnavailable);

        Assert.DoesNotContain(p.Errors, e => e.Code == ErrorCodes.InsufficientBalance);
    }

    [Theory]
    [InlineData("王", true)]
    [InlineData("👨‍👩‍👧‍👦家", true)]                                   // emoji 家庭算 1 個字
    [InlineData("一二三四五六七八九十一二三四五六七八九十一二三四五六七八九十", true)]   // 30 字
    [InlineData("一二三四五六七八九十一二三四五六七八九十一二三四五六七八九十一", false)] // 31 字
    [InlineData("王\u0000明", false)]
    [InlineData("   ", false)]
    public async Task Validate_RecipientName_LengthAndControlChars(string name, bool ok)
    {
        var res = await _demo.Validate(Order((Pnk, 1)) with { Recipient = Recipient with { Name = name } });

        if (ok) Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        else Assert.Equal("recipient.name", (await ProblemAssert.IsProblem(res, 422, ErrorCodes.InvalidRecipient)).Errors.Single().Field);
    }

    [Theory]
    [InlineData("091234567")]
    [InlineData("08123456789")]
    [InlineData("0912-345-678")]
    [InlineData("０９１２３４５６７８")]   // 全形數字
    [InlineData("09123\n45678")]   // 頭尾的空白與換行會先被 Trim，中間的不會
    public async Task Validate_RejectsInvalidPhone(string phone)
    {
        var res = await _demo.Validate(Order((Pnk, 1)) with { Recipient = Recipient with { Phone = phone } });
        Assert.Equal("recipient.phone", (await ProblemAssert.IsProblem(res, 422, ErrorCodes.InvalidRecipient)).Errors.Single().Field);
    }

    [Fact]
    public async Task Create_WhenStockRunsOutAfterValidate_Returns422_AndChangesNothing()
    {
        var req = Order((Pnk, 1), (Tit, 15));
        var token = (await _demo.ValidateOk(req)).ValidationToken;

        // 檢核之後，另一張訂單先買走 6 台（剩 14 台，不夠 15 台）
        await _demo.PlaceOk(Order((Tit, 6)));
        var balance = await _demo.Balance();

        var res = await _demo.Create(req with { ValidationToken = token }, Guid.NewGuid().ToString());
        var p = await ProblemAssert.IsProblem(res, 422, ErrorCodes.OutOfStock);

        // 全有或全無：第 1 列（Pnk）沒有被扣
        Assert.Equal("items[1].quantity", p.Errors.Single().Field);
        Assert.Equal(100, await _demo.Stock(Pnk));
        Assert.Equal(14, await _demo.Stock(Tit));
        Assert.Equal(balance, await _demo.Balance());
    }

    // ───────────── 格式錯誤（400，不是 422）

    [Theory]
    [InlineData("""{"items":[{"productId":"IP15-128-PNK","quantity":1,"price":1}],"recipient":{"name":"王","phone":"0912345678","address":"台北市中正區"}}""", "items[0].price")]
    [InlineData("""{"items":[{"productId":"IP15-128-PNK","quantity":"1"}],"recipient":{"name":"王","phone":"0912345678","address":"台北市中正區"}}""", "items[0].quantity")]
    [InlineData("""{"items":[{"productId":"IP15-128-PNK","quantity":1.5}],"recipient":{"name":"王","phone":"0912345678","address":"台北市中正區"}}""", "items[0].quantity")]
    [InlineData("""{"items":[{"productId":"IP15-128-PNK","quantity":1}]}""", "recipient")]
    public async Task Validate_WithMalformedBody_Returns400(string json, string field)
    {
        var p = await ProblemAssert.IsProblem(await _demo.PostJsonText(ValidateUrl, json), 400, ErrorCodes.ValidationFailed);
        Assert.Contains(p.Errors, e => e.Field == field);
    }

    // ───────────── 查詢權限

    [Theory]
    [InlineData("ORD-20261217-000001")]   // 格式正確但不存在
    [InlineData("ord-20261217-000001")]
    [InlineData("ORD-1")]
    [InlineData("..%2F..%2Fetc")]
    public async Task GetOrder_NotFoundOrBadFormat_Returns404(string orderId)
    {
        await ProblemAssert.IsProblem(await _demo.GetAsync($"/api/orders/{orderId}"), 404, ErrorCodes.OrderNotFound);
    }

    [Fact]
    public async Task GetOrder_OfAnotherUser_Returns404_SameAsNotFound()
    {
        var order = await _demo.PlaceOk(Order((Pnk, 1)));
        var poor = _factory.CreateAuthenticatedClient("poor");

        var p = await ProblemAssert.IsProblem(await poor.GetAsync($"/api/orders/{order.OrderId}"), 404, ErrorCodes.OrderNotFound);
        Assert.Empty(p.Errors);
    }

    [Fact]
    public async Task OrderEndpoints_RequireLogin()
    {
        var anon = _factory.CreateClient();
        await ProblemAssert.IsProblem(await anon.Validate(Order((Pnk, 1))), 401, ErrorCodes.Unauthorized);
        await ProblemAssert.IsProblem(await anon.Create(Order((Pnk, 1)), Guid.NewGuid().ToString()), 401, ErrorCodes.Unauthorized);
        await ProblemAssert.IsProblem(await anon.GetAsync("/api/orders/ORD-20261217-000001"), 401, ErrorCodes.Unauthorized);
    }
}
