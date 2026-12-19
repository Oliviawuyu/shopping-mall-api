using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Infrastructure;

/// <summary>Mock 資料。商品介紹為自行撰寫的純文字，不含 HTML。</summary>
public static class SeedData
{
    public static IEnumerable<Product> Products() =>
    [
        new()
        {
            ProductId = "IP16P-256-BLK", Name = "iPhone 16 Pro 256GB 黑色", Series = "iPhone 16 Pro",
            Description = "專業級三鏡頭與鈦金屬機身，256GB 容量適合大量拍攝影片。黑色外觀低調耐看。",
            Price = 36900m, Stock = 50, Status = ProductStatus.Active,
        },
        new()
        {
            ProductId = "IP16P-256-WHT", Name = "iPhone 16 Pro 256GB 白色", Series = "iPhone 16 Pro",
            Description = "與黑色款相同規格的白色版本，256GB 容量，適合重視拍照與效能的使用者。",
            Price = 36900m, Stock = 50, Status = ProductStatus.Active,
        },
        new()
        {
            ProductId = "IP16-128-BLU", Name = "iPhone 16 128GB 藍色", Series = "iPhone 16",
            Description = "日常使用的標準機型，128GB 容量足以應付一般需求。藍色機身清爽明亮。",
            Price = 27900m, Stock = 200, Status = ProductStatus.Active,
        },
        new()
        {
            ProductId = "IP15-128-PNK", Name = "iPhone 15 128GB 粉紅", Series = "iPhone 15",
            Description = "上一代機型，價格親民、功能完整。粉紅色外觀柔和。",
            Price = 24900m, Stock = 100, Status = ProductStatus.Active,
        },
        new()
        {
            ProductId = "IP16PM-1T-TIT", Name = "iPhone 16 Pro Max 1TB 鈦色", Series = "iPhone 16 Pro",
            Description = "大螢幕與 1TB 超大容量的頂規機型，數量有限。",
            Price = 54900m, Stock = 20, Status = ProductStatus.Active,
        },
        new()
        {
            ProductId = "IP13-128-OLD", Name = "iPhone 13 128GB", Series = "iPhone 13",
            Description = "已停售的舊款機型，僅供展示。",
            Price = 18900m, Stock = 0, Status = ProductStatus.Discontinued,
        },
    ];

    /// <summary>
    /// 預設帳號。只放 BCrypt 雜湊，不放明文（密碼見 README：demo／Demo@1234、poor／Poor@1234）。
    /// 雜湊以 PasswordHasher 相同參數預先計算（work factor 12，各自隨機 salt）。
    /// </summary>
    public static IEnumerable<User> Users() =>
    [
        new()
        {
            Username = "demo", DisplayName = "測試用戶",
            PasswordHash = "$2a$12$u845D41ObjIjrDVMH.GGBuAKJkL0dJ94lvHZcFdYGOoitkd/sLUGC",
        },
        new()
        {
            Username = "poor", DisplayName = "餘額不足測試",
            PasswordHash = "$2a$12$WssACOhGO9KTBba0/tHoYuotBuwaC8STvDahRVim.J.Ne8t1duB4O",
        },
    ];

    public static IEnumerable<Account> Accounts() =>
    [
        new() { Username = "demo", Balance = 1_000_000m },
        new() { Username = "poor", Balance = 1_000m },
    ];
}
