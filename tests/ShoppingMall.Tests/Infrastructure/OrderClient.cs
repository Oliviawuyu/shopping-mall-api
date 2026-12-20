using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ShoppingMall.Tests.Infrastructure;

// 測試用的請求／回應模型（刻意不直接引用正式 DTO：測試的是「對外的 JSON 長相」）
public sealed record ItemReq(string? ProductId, int Quantity);
public sealed record RecipientReq(string? Name, string? Phone, string? Address);
public sealed record OrderReq(List<ItemReq> Items, RecipientReq Recipient, string? Remark = "", string? ValidationToken = null);

public sealed record LineDto(string ProductId, string Name, int Quantity, decimal UnitPrice, decimal LineAmount);
public sealed record SummaryDto(List<LineDto> Items, decimal TotalAmount, string Currency, decimal AvailableBalance, RecipientReq Recipient, string Remark);
public sealed record ValidateDto(SummaryDto Summary, string ValidationToken, DateTime ExpiresAt);
public sealed record OrderDto(
    string OrderId, string Status, DateTime CreatedAt, List<LineDto> Items, decimal TotalAmount,
    RecipientReq Recipient, string Remark, decimal? RemainingBalance);

public static class OrderClient
{
    public const string ValidateUrl = "/api/orders/validate";
    public const string OrdersUrl = "/api/orders";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,   // 沒有 token 時不送 validationToken 欄位
    };

    public static readonly RecipientReq Recipient = new("王小明", "0912345678", "台北市中正區重慶南路一段122號");

    public static OrderReq Order(params (string Id, int Qty)[] items)
    {
        return new OrderReq(items.Select(i => new ItemReq(i.Id, i.Qty)).ToList(), Recipient);
    }

    public static Task<HttpResponseMessage> Validate(this HttpClient client, OrderReq req)
    {
        return client.PostAsJsonAsync(ValidateUrl, req with { ValidationToken = null }, Json);
    }

    /// <summary>檢核並斷言通過，回傳結果（含 token）。</summary>
    public static async Task<ValidateDto> ValidateOk(this HttpClient client, OrderReq req)
    {
        var res = await client.Validate(req);
        var raw = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"validate 預期 200：{raw}");
        return await res.ReadData<ValidateDto>();
    }

    public static Task<HttpResponseMessage> Create(this HttpClient client, OrderReq req, string? idempotencyKey)
    {
        var msg = new HttpRequestMessage(HttpMethod.Post, OrdersUrl) { Content = JsonContent.Create(req, options: Json) };
        if (idempotencyKey is not null) msg.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        return client.SendAsync(msg);
    }

    /// <summary>檢核 → 建單，斷言 201，回傳訂單。</summary>
    public static async Task<OrderDto> PlaceOk(this HttpClient client, OrderReq req, string? idempotencyKey = null)
    {
        var token = (await client.ValidateOk(req)).ValidationToken;
        var res = await client.Create(req with { ValidationToken = token }, idempotencyKey ?? Guid.NewGuid().ToString());
        var raw = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == HttpStatusCode.Created, $"建單預期 201：{raw}");
        Assert.False(res.Headers.Contains("Idempotent-Replayed"), "預期是新訂單，不是重播");
        return await res.ReadData<OrderDto>();
    }

    public static async Task<decimal> Balance(this HttpClient client)
    {
        return (await client.GetData<JsonElement>("/api/account")).GetProperty("availableBalance").GetDecimal();
    }

    public static async Task<int> Stock(this HttpClient client, string productId)
    {
        // pageSize=50（上限）一頁就能拿到全部 27 個商品
        var page = await client.GetData<JsonElement>("/api/products?pageSize=50");
        return page.GetProperty("items").EnumerateArray().Single(p => p.GetProperty("productId").GetString() == productId)
            .GetProperty("stock").GetInt32();
    }
}
