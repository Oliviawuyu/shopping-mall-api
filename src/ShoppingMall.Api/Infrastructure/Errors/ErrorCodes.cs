namespace ShoppingMall.Api.Infrastructure.Errors;

/// <summary>錯誤碼集中管理。各處一律引用這裡的常數，不手打字串。</summary>
public static class ErrorCodes
{
    // 驗證與登入
    public const string InvalidCredentials = "INVALID_CREDENTIALS";
    public const string AccountLocked = "ACCOUNT_LOCKED";
    public const string TokenExpired = "TOKEN_EXPIRED";
    public const string RefreshTokenInvalid = "REFRESH_TOKEN_INVALID";
    public const string RefreshTokenReused = "REFRESH_TOKEN_REUSED";
    public const string Unauthorized = "UNAUTHORIZED";

    // 請求格式
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string IdempotencyKeyInvalid = "IDEMPOTENCY_KEY_INVALID";

    // 訂單業務檢核
    public const string OrderValidationFailed = "ORDER_VALIDATION_FAILED";
    public const string InvalidItems = "INVALID_ITEMS";
    public const string DuplicateProduct = "DUPLICATE_PRODUCT";
    public const string InvalidRecipient = "INVALID_RECIPIENT";
    public const string ProductNotFound = "PRODUCT_NOT_FOUND";
    public const string ProductUnavailable = "PRODUCT_UNAVAILABLE";
    public const string InvalidQuantity = "INVALID_QUANTITY";
    public const string OutOfStock = "OUT_OF_STOCK";
    public const string InsufficientBalance = "INSUFFICIENT_BALANCE";
    public const string ValidationExpired = "VALIDATION_EXPIRED";
    public const string IdempotencyConflict = "IDEMPOTENCY_CONFLICT";
    public const string OrderNotFound = "ORDER_NOT_FOUND";

    // 框架與基礎設施
    public const string TooManyRequests = "TOO_MANY_REQUESTS";
    public const string Forbidden = "FORBIDDEN";
    public const string NotFound = "NOT_FOUND";
    public const string MethodNotAllowed = "METHOD_NOT_ALLOWED";
    public const string PayloadTooLarge = "PAYLOAD_TOO_LARGE";
    public const string UnsupportedMediaType = "UNSUPPORTED_MEDIA_TYPE";
    public const string InternalError = "INTERNAL_ERROR";

    /// <summary>框架自己產生、沒有指定錯誤碼的回應，依狀態碼給預設錯誤碼。</summary>
    public static string FromStatus(int status)
    {
        return status switch
        {
            400 => ValidationFailed,
            401 => Unauthorized,
            403 => Forbidden,
            404 => NotFound,
            405 => MethodNotAllowed,
            409 => IdempotencyConflict,
            413 => PayloadTooLarge,
            415 => UnsupportedMediaType,
            422 => OrderValidationFailed,
            429 => TooManyRequests,
            _ => InternalError,
        };
    }

    /// <summary>回應的 message（使用者可讀的簡短說明）。</summary>
    public static string Message(string code)
    {
        return code switch
        {
            InvalidCredentials => "帳號或密碼錯誤",
            AccountLocked => "登入失敗次數過多，請稍後再試",
            TokenExpired => "登入已逾時",
            RefreshTokenInvalid => "登入已失效，請重新登入",
            RefreshTokenReused => "登入已失效，請重新登入",
            Unauthorized => "尚未登入或登入已失效",
            ValidationFailed => "請求格式不正確",
            IdempotencyKeyInvalid => "缺少或格式不正確的 Idempotency-Key",
            OrderValidationFailed => "訂單檢核失敗",
            InvalidItems => "訂單明細數量不正確",
            DuplicateProduct => "訂單明細內商品重複",
            InvalidRecipient => "收件資料格式不正確",
            ProductNotFound => "找不到此商品",
            ProductUnavailable => "商品已停售",
            InvalidQuantity => "數量必須為 1～99",
            OutOfStock => "庫存不足",
            InsufficientBalance => "帳戶餘額不足",
            ValidationExpired => "檢核已過期或價格已更新，請重新檢核",
            IdempotencyConflict => "相同的 Idempotency-Key 已用於不同內容的訂單",
            OrderNotFound => "找不到此訂單",
            TooManyRequests => "請求過於頻繁，請稍後再試",
            Forbidden => "沒有權限執行此操作",
            NotFound => "找不到資源",
            MethodNotAllowed => "不支援此 HTTP 方法",
            PayloadTooLarge => "請求內容過大",
            UnsupportedMediaType => "僅支援 application/json",
            _ => "系統錯誤，請稍後再試",
        };
    }
}
