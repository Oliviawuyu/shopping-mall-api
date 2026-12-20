using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using ShoppingMall.Api.Infrastructure.Security;

namespace ShoppingMall.Api.Services;

/// <summary>token 內的明細：商品代號、數量、檢核當下的單價（固定格式字串）。</summary>
public sealed record TokenItem(
    [property: JsonPropertyName("p")] string ProductId,
    [property: JsonPropertyName("q")] int Quantity,
    [property: JsonPropertyName("price")] string Price);

public sealed record TokenPayload(
    [property: JsonPropertyName("v")] int Version,
    [property: JsonPropertyName("u")] string User,
    [property: JsonPropertyName("exp")] long ExpiresAt,
    [property: JsonPropertyName("items")] IReadOnlyList<TokenItem> Items)
{
    /// <summary>鎖內重新檢核後，比對「現在的價格」是否與檢核時相同。</summary>
    public bool PricesMatch(IReadOnlyList<ValidatedLine> lines)
    {
        if (lines.Count != Items.Count) return false;
        var prices = Items.ToDictionary(i => i.ProductId, i => i.Price, StringComparer.Ordinal);
        return lines.All(l => prices.TryGetValue(l.ProductId, out var p) && p == ValidationTokenService.FormatPrice(l.UnitPrice));
    }
}

/// <summary>
/// 檢核 token：證明「這張訂單剛剛通過檢核，且價格是當時的價格」。
/// 格式：Base64Url(payload JSON) + "." + Base64Url(HMAC-SHA256(payload))。
/// 無狀態：伺服器不儲存發出的 token，靠簽章確認沒被竄改。金鑰與 JWT 分開。
/// </summary>
public sealed class ValidationTokenService
{
    private readonly IOptions<SecretKeys> _keys;
    private readonly TimeProvider _time;

    public ValidationTokenService(IOptions<SecretKeys> keys, TimeProvider time)
    {
        _keys = keys;
        _time = time;
    }

    public const int CurrentVersion = 1;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    private const int MaxTokenLength = 4096;

    private static readonly JsonSerializerOptions Json = new();

    /// <summary>價格以固定格式序列化，避免 36900 與 36900.00 被視為不同。</summary>
    public static string FormatPrice(decimal price)
    {
        return price.ToString("0.##", CultureInfo.InvariantCulture);
    }

    public (string Token, DateTimeOffset ExpiresAt) Issue(string user, IReadOnlyList<ValidatedLine> lines)
    {
        // 去掉毫秒，讓回應的 expiresAt 與 token 內的 exp 完全一致
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds((_time.GetUtcNow() + Lifetime).ToUnixTimeSeconds());
        var payload = new TokenPayload(
            CurrentVersion,
            user,
            expiresAt.ToUnixTimeSeconds(),
            lines.OrderBy(l => l.ProductId, StringComparer.Ordinal)
                 .Select(l => new TokenItem(l.ProductId, l.Quantity, FormatPrice(l.UnitPrice)))
                 .ToList());

        var body = JsonSerializer.SerializeToUtf8Bytes(payload, Json);
        var token = Base64Url.EncodeToString(body) + "." + Base64Url.EncodeToString(Sign(body));
        return (token, expiresAt);
    }

    /// <summary>
    /// 驗證簽章、版本、使用者、到期時間，以及明細（productId、quantity）與請求一致。
    /// 價格不在這裡比對：要在鎖內重新讀價格後才比對（<see cref="TokenPayload.PricesMatch"/>）。
    /// </summary>
    public bool TryVerify(string? token, string user, IReadOnlyList<Dtos.OrderItemRequest?> items, out TokenPayload payload)
    {
        payload = null!;
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength) return false;

        var dot = token.IndexOf('.');
        if (dot <= 0 || dot != token.LastIndexOf('.')) return false;

        byte[] body, signature;
        try
        {
            body = Base64Url.DecodeFromChars(token.AsSpan(0, dot));
            signature = Base64Url.DecodeFromChars(token.AsSpan(dot + 1));
        }
        catch (FormatException)
        {
            return false;
        }

        // 檢查有沒有被竄改：用金鑰對送來的內容重算一次簽章，和送來的簽章比對。
        // 別人可以改內容（例如把價格改成 1 元），但沒有金鑰就算不出正確的簽章。
        //
        // FixedTimeEquals：不管哪裡不同都會全部比完，花的時間固定。
        // 一般的比較遇到第一個不同就停止，攻擊者可以從時間長短推測前面猜對了幾個（時間差攻擊）。
        //
        // 簽章通過後才解析 JSON：先確認是自己發出的，才讀取內容。
        if (!CryptographicOperations.FixedTimeEquals(Sign(body), signature)) return false;

        TokenPayload? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<TokenPayload>(body, Json);
        }
        catch (JsonException)
        {
            return false;
        }

        if (parsed is null || parsed.Items is null
            || parsed.Version != CurrentVersion
            || !string.Equals(parsed.User, user, StringComparison.Ordinal)
            || _time.GetUtcNow().ToUnixTimeSeconds() >= parsed.ExpiresAt)
            return false;

        // 比對「這次要買的」和「當初檢核過的」商品、數量是否相同，避免檢核一份、下單另一份
        // （例如檢核 iPhone × 1，下單時改成 × 5）。
        // token 有簽章改不了，但請求另外帶的 items 可以改，而建單用的是 items，所以兩份要比對。
        // SequenceEqual 會連順序一起比，所以兩邊先排序；商品相同、只是順序不同時仍算相同。
        // requested：這次請求的明細
        var requested = items
            .Select(i => (Id: i?.ProductId ?? "", Qty: i?.Quantity ?? 0))
            .OrderBy(x => x.Id, StringComparer.Ordinal).ThenBy(x => x.Qty)
            .ToList();
        // signed：token 裡記錄的明細
        var signed = parsed.Items
            .Select(i => (Id: i.ProductId, Qty: i.Quantity))
            .OrderBy(x => x.Id, StringComparer.Ordinal).ThenBy(x => x.Qty)
            .ToList();
        if (!requested.SequenceEqual(signed)) return false;

        payload = parsed;
        return true;
    }

    /// <summary>用只有後端知道的金鑰計算簽章（HMAC-SHA256）。內容或金鑰不同，結果就不同。</summary>
    private byte[] Sign(byte[] body)
    {
        return HMACSHA256.HashData(_keys.Value.ValidationHmacKey, body);
    }
}
