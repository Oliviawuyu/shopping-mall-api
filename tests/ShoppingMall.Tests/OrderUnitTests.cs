using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using ShoppingMall.Api.Domain;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Infrastructure.Security;
using ShoppingMall.Api.Services;

namespace ShoppingMall.Tests;

/// <summary>檢核 token 的簽章、期限、綁定的使用者與明細。</summary>
public sealed class ValidationTokenTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));
    private readonly ValidationTokenService _tokens;

    private static readonly ValidatedLine Blk = new("IP16P-256-BLK", "黑", 2, 36900);
    private static readonly ValidatedLine Pnk = new("IP15-128-PNK", "粉", 1, 24900);

    public ValidationTokenTests()
    {
        _tokens = NewService(RandomNumberGenerator.GetBytes(32));
    }

    private ValidationTokenService NewService(byte[] key)
    {
        return new ValidationTokenService(Options.Create(new SecretKeys { ValidationHmacKey = key }), _time);
    }

    private static List<OrderItemRequest?> Req(params (string Id, int Qty)[] items)
    {
        return items.Select(i => (OrderItemRequest?)new OrderItemRequest(i.Id, i.Qty)).ToList();
    }

    [Fact]
    public void Issue_ThenVerify_Succeeds_RegardlessOfItemOrder()
    {
        var (token, expiresAt) = _tokens.Issue("demo", [Blk, Pnk]);

        Assert.Equal(_time.GetUtcNow().AddMinutes(5), expiresAt);
        Assert.True(_tokens.TryVerify(token, "demo", Req((Pnk.ProductId, 1), (Blk.ProductId, 2)), out var payload));
        Assert.True(payload.PricesMatch([Pnk, Blk]));
    }

    [Fact]
    public void Verify_FailsAfterFiveMinutes()
    {
        var (token, _) = _tokens.Issue("demo", [Blk]);

        _time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        Assert.True(_tokens.TryVerify(token, "demo", Req((Blk.ProductId, 2)), out _));

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_tokens.TryVerify(token, "demo", Req((Blk.ProductId, 2)), out _));
    }

    [Fact]
    public void Verify_Fails_ForOtherUser_OtherQuantity_OrExtraItem()
    {
        var (token, _) = _tokens.Issue("demo", [Blk]);

        Assert.False(_tokens.TryVerify(token, "poor", Req((Blk.ProductId, 2)), out _));
        Assert.False(_tokens.TryVerify(token, "demo", Req((Blk.ProductId, 3)), out _));
        Assert.False(_tokens.TryVerify(token, "demo", Req((Blk.ProductId, 2), (Pnk.ProductId, 1)), out _));
        Assert.False(_tokens.TryVerify(token, "demo", Req(("ip16p-256-blk", 2)), out _));   // 大小寫不同
    }

    [Fact]
    public void Verify_Fails_WhenSignedWithAnotherKey()
    {
        var (token, _) = NewService(RandomNumberGenerator.GetBytes(32)).Issue("demo", [Blk]);
        Assert.False(_tokens.TryVerify(token, "demo", Req((Blk.ProductId, 2)), out _));
    }

    [Fact]
    public void Verify_Fails_WhenPayloadIsEdited_EvenIfStillValidJson()
    {
        // 把 payload 裡的數量從 2 改成 1，重新編碼，簽章保留原本的 → 簽章對不上
        var (token, _) = _tokens.Issue("demo", [Blk]);
        var parts = token.Split('.');
        var json = System.Text.Encoding.UTF8.GetString(System.Buffers.Text.Base64Url.DecodeFromChars(parts[0]));
        var forged = System.Buffers.Text.Base64Url.EncodeToString(System.Text.Encoding.UTF8.GetBytes(json.Replace("\"q\":2", "\"q\":1")));

        Assert.False(_tokens.TryVerify($"{forged}.{parts[1]}", "demo", Req((Blk.ProductId, 1)), out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("a.b.c")]
    [InlineData(".")]
    [InlineData("!!!.???")]
    [InlineData("eyJ2IjoxfQ.")]
    public void Verify_RejectsGarbage_WithoutThrowing(string? token)
    {
        Assert.False(_tokens.TryVerify(token, "demo", Req((Blk.ProductId, 2)), out _));
    }

    [Fact]
    public void PricesMatch_DetectsPriceChange_AndTreatsTrailingZerosAsEqual()
    {
        var (token, _) = _tokens.Issue("demo", [Blk]);
        _tokens.TryVerify(token, "demo", Req((Blk.ProductId, 2)), out var payload);

        Assert.True(payload.PricesMatch([Blk with { UnitPrice = 36900.00m }]));
        Assert.False(payload.PricesMatch([Blk with { UnitPrice = 39900 }]));
    }
}

/// <summary>冪等比對內容、加鎖順序、訂單編號的規則。</summary>
public sealed class OrderRuleTests
{
    private static OrderInput Input(string remark = "", params (string? Id, int Qty)[] items)
    {
        return OrderInput.From(
            items.Select(i => (OrderItemRequest?)new OrderItemRequest(i.Id, i.Qty)).ToList(),
            new RecipientRequest("王小明", "0912345678", "台北市中正區重慶南路一段122號"),
            remark);
    }

    [Fact]
    public void RequestHash_IgnoresItemOrder_AndNormalizedWhitespace()
    {
        var a = OrderService.RequestHash(Input("請下午送", ("A", 1), ("B", 2)));
        var b = OrderService.RequestHash(Input("  請下午\n送 ", ("B", 2), ("A", 1)));

        Assert.Equal(a, b);
    }

    [Fact]
    public void RequestHash_ChangesWithQuantity_Recipient_OrRemark()
    {
        var baseline = OrderService.RequestHash(Input("", ("A", 1)));

        Assert.NotEqual(baseline, OrderService.RequestHash(Input("", ("A", 2))));
        Assert.NotEqual(baseline, OrderService.RequestHash(Input("x", ("A", 1))));
        Assert.NotEqual(baseline, OrderService.RequestHash(Input("", ("a", 1))));
        var otherRecipient = Input("", ("A", 1)) with { Recipient = new Recipient("王小華", "0912345678", "台北市中正區重慶南路一段122號") };
        Assert.NotEqual(baseline, OrderService.RequestHash(otherRecipient));
    }

    [Fact]
    public void LockKeys_AccountFirst_ThenDistinctProductsInOrdinalOrder()
    {
        var keys = OrderService.LockKeys("demo", Input("", ("b", 1), ("B", 1), ("A", 1), ("B", 2), (null, 1), ("bad id!", 1)).Items);

        Assert.Equal(["account:demo", "product:A", "product:B", "product:b"], keys);
    }

    [Fact]
    public void LockKeys_WithTooManyItems_OnlyLocksAccount()
    {
        var items = Enumerable.Range(0, 11).Select(i => ($"P{i}", 1)).Select(t => ((string?)t.Item1, t.Item2)).ToArray();
        Assert.Equal(["account:demo"], OrderService.LockKeys("demo", Input("", items).Items));
    }

    [Theory]
    [InlineData("2026-12-17T15:59:59Z", "ORD-20261217-000001")]   // 台灣 23:59:59
    [InlineData("2026-12-17T16:00:00Z", "ORD-20261218-000001")]   // 台灣隔天 00:00
    public void OrderId_UsesTaiwanDate_AndEachDateStartsFromOne(string utc, string expected)
    {
        Assert.Equal(expected, new OrderIdGenerator().Next(DateTimeOffset.Parse(utc)));
    }

    [Fact]
    public void IdempotencyStore_ExpiresAfter24Hours()
    {
        var time = new FakeTimeProvider();
        var store = new IdempotencyStore(time);
        var response = new OrderResponse("ORD-20261217-000001", OrderStatus.Created, DateTime.UtcNow, [], 0,
            new RecipientResponse("", "", ""), "");
        store.Save("demo", "k", new IdempotencyRecord("hash", response, time.GetUtcNow()));

        time.Advance(TimeSpan.FromHours(24) - TimeSpan.FromSeconds(1));
        Assert.True(store.TryGet("demo", "k", out _));
        Assert.False(store.TryGet("poor", "k", out _));   // 以「使用者 + Key」為範圍

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(store.TryGet("demo", "k", out _));
    }
}
