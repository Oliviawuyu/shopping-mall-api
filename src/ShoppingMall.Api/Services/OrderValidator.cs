using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ShoppingMall.Api.Domain;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Repositories;

namespace ShoppingMall.Api.Services;

/// <summary>整理過的訂單輸入：收件資料與備註已 Trim、去除控制字元；明細保持原樣交給檢核。</summary>
public sealed record OrderInput(IReadOnlyList<OrderItemRequest?> Items, Recipient Recipient, string Remark)
{
    public static OrderInput From(IReadOnlyList<OrderItemRequest?> items, RecipientRequest recipient, string? remark)
    {
        return new OrderInput(
            items,
            new Recipient(
                (recipient.Name ?? "").Trim(),
                (recipient.Phone ?? "").Trim(),
                (recipient.Address ?? "").Trim()),
            RemoveControlChars(remark ?? "").Trim());
    }

    private static string RemoveControlChars(string s)
    {
        if (!s.Any(char.IsControl)) return s;
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            if (!char.IsControl(c)) sb.Append(c);
        return sb.ToString();
    }
}

/// <summary>通過檢核的明細。價格為檢核當下從 Repository 讀到的值（只讀一次）。</summary>
public sealed record ValidatedLine(string ProductId, string Name, int Quantity, decimal UnitPrice)
{
    public decimal LineAmount
    {
        get { return UnitPrice * Quantity; }
    }
}

public sealed record OrderCheck(IReadOnlyList<ApiError> Errors, IReadOnlyList<ValidatedLine> Lines)
{
    public bool IsValid
    {
        get { return Errors.Count == 0; }
    }

    public decimal TotalAmount
    {
        get { return Lines.Sum(l => l.LineAmount); }
    }
}

/// <summary>
/// 訂單業務檢核（8 項規則）。validate API 與建單共用同一份邏輯。
/// 本類別「一律不取鎖」：建單時呼叫端已持有帳戶鎖與商品鎖，若這裡再取同一把鎖，
/// SemaphoreSlim 不可重入，會卡死自己。
/// 錯誤訊息不包含使用者輸入的原值（避免反射型 XSS 與 Log Injection）。
/// </summary>
public sealed class OrderValidator
{
    private readonly IProductRepository _products;

    public OrderValidator(IProductRepository products)
    {
        _products = products;
    }

    public const int MaxItems = 10;
    public const int MinQuantity = 1;
    public const int MaxQuantity = 99;

    private static readonly Regex ProductIdFormat = new(@"^[A-Za-z0-9-]{1,32}\z", RegexOptions.Compiled);
    private static readonly Regex PhoneFormat = new(@"^09[0-9]{8}\z", RegexOptions.Compiled);

    public static bool IsValidProductId(string? id)
    {
        return id is not null && ProductIdFormat.IsMatch(id);
    }

    public OrderCheck Validate(OrderInput input, decimal availableBalance)
    {
        var errors = new List<ApiError>();
        var lines = new List<ValidatedLine>();

        // 規則 1：明細 1～10 列。失敗時只回這個錯誤（後面的檢查沒有意義）
        if (input.Items.Count is 0 or > MaxItems)
        {
            errors.Add(new ApiError("items", ErrorCodes.InvalidItems, $"訂單明細需為 1～{MaxItems} 列"));
            return new OrderCheck(errors, lines);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < input.Items.Count; i++)
        {
            var item = input.Items[i];
            var productId = item?.ProductId;
            var quantity = item?.Quantity ?? 0;
            var idField = $"items[{i}].productId";
            var qtyField = $"items[{i}].quantity";

            // 規則 2：同一商品不可重複（第二次出現的那列標錯，並跳過該列其他檢查）
            if (productId is not null && !seen.Add(productId))
            {
                errors.Add(new ApiError(idField, ErrorCodes.DuplicateProduct, "訂單明細內商品重複"));
                continue;
            }

            // 規則 3：格式正確且存在（區分大小寫）
            var lineOk = true;
            Product? product = null;
            if (!IsValidProductId(productId) || !_products.TryGet(productId!, out product))
            {
                errors.Add(new ApiError(idField, ErrorCodes.ProductNotFound, "找不到此商品"));
                lineOk = false;
            }
            // 規則 4：販售中
            else if (product.Status != ProductStatus.Active)
            {
                errors.Add(new ApiError(idField, ErrorCodes.ProductUnavailable, "商品已停售"));
                lineOk = false;
            }

            // 規則 5：數量 1～99（與商品是否存在無關，一起回報）
            if (quantity is < MinQuantity or > MaxQuantity)
            {
                errors.Add(new ApiError(qtyField, ErrorCodes.InvalidQuantity, $"數量必須為 {MinQuantity}～{MaxQuantity}"));
                lineOk = false;
            }

            if (!lineOk) continue;

            // 規則 6：庫存（只在 3～5 都通過時檢查）。庫存與價格各讀一次存到區域變數，
            // 避免「檢查時」與「計算時」讀到不同的值
            var stock = product!.Stock;
            var price = product.Price;
            if (stock < quantity)
            {
                errors.Add(new ApiError(qtyField, ErrorCodes.OutOfStock, $"庫存不足，剩餘 {stock} 件"));
                continue;
            }

            lines.Add(new ValidatedLine(product.ProductId, product.Name, quantity, price));
        }

        // 規則 7：餘額。只在所有明細都有效時檢查，否則總金額沒有意義
        if (errors.Count == 0)
        {
            var total = lines.Sum(l => l.LineAmount);
            if (total > availableBalance)
                errors.Add(new ApiError(null, ErrorCodes.InsufficientBalance, "帳戶餘額不足"));
        }

        // 規則 8：收件資料（與明細無關，一律檢查，讓使用者一次看到所有錯誤）
        ValidateRecipient(input.Recipient, errors);

        return new OrderCheck(errors, errors.Count == 0 ? lines : []);
    }

    private static void ValidateRecipient(Recipient r, List<ApiError> errors)
    {
        if (!IsText(r.Name, 1, 30))
            errors.Add(new ApiError("recipient.name", ErrorCodes.InvalidRecipient, "收件人姓名需為 1～30 字"));
        if (!PhoneFormat.IsMatch(r.Phone))
            errors.Add(new ApiError("recipient.phone", ErrorCodes.InvalidRecipient, "聯絡電話需為 09 開頭的 10 碼手機號碼"));
        if (!IsText(r.Address, 5, 100))
            errors.Add(new ApiError("recipient.address", ErrorCodes.InvalidRecipient, "收件地址需為 5～100 字"));
    }

    /// <summary>
    /// 長度以「使用者看到的字數」計算（StringInfo 文字元素：中文字、emoji 各算 1 個），
    /// 並拒絕控制字元（換行、Tab、NUL…）。
    /// </summary>
    private static bool IsText(string s, int min, int max)
    {
        if (s.Any(char.IsControl)) return false;
        var length = new StringInfo(s).LengthInTextElements;
        return length >= min && length <= max;
    }
}
