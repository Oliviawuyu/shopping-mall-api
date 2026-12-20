using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Infrastructure;

/// <summary>Mock 資料。商品介紹為自行撰寫的純文字，不含 HTML。</summary>
public static class SeedData
{
    /// <summary>
    /// 27 個商品（iPhone 8、Apple Watch 5、MacBook 5、iPad 4、AirPods 3、Mac 2），商品清單每頁 9 個共 3 頁。
    /// 價格為示意用，非官方售價。刻意包含幾種狀態，方便前端與測試：
    /// 停售（IP13-128-OLD、AW9-41-OLD）、缺貨（MBP14-M4M-SBK 庫存 0）、
    /// 庫存少（IP16PM-1T-TIT 20 件，併發測試用；MBP16-M4P-SLV 8 件，顯示「僅剩 N 件」）。
    /// 前 6 個 iPhone 為測試使用的資料，不要修改。
    /// </summary>
    public static IEnumerable<Product> Products()
    {
        return
        [
            // ── iPhone
            P("IP16P-256-BLK", "iPhone 16 Pro 256GB 黑色", "iPhone 16 Pro", 36900, 50,
                "專業級三鏡頭與鈦金屬機身，256GB 容量適合大量拍攝影片。黑色外觀低調耐看。"),
            P("IP16P-256-WHT", "iPhone 16 Pro 256GB 白色", "iPhone 16 Pro", 36900, 50,
                "與黑色款相同規格的白色版本，256GB 容量，適合重視拍照與效能的使用者。"),
            P("IP16-128-BLU", "iPhone 16 128GB 藍色", "iPhone 16", 27900, 200,
                "日常使用的標準機型，128GB 容量足以應付一般需求。藍色機身清爽明亮。"),
            P("IP15-128-PNK", "iPhone 15 128GB 粉紅", "iPhone 15", 24900, 100,
                "上一代機型，價格親民、功能完整。粉紅色外觀柔和。"),
            P("IP16PM-1T-TIT", "iPhone 16 Pro Max 1TB 鈦色", "iPhone 16 Pro", 54900, 20,
                "大螢幕與 1TB 超大容量的頂規機型，數量有限。"),
            P("IP13-128-OLD", "iPhone 13 128GB", "iPhone 13", 18900, 0,
                "已停售的舊款機型，僅供展示。", ProductStatus.Discontinued),
            P("IP16PL-128-BLK", "iPhone 16 Plus 128GB 黑色", "iPhone 16", 30900, 80,
                "大螢幕標準機型，電池續航更長，適合追劇與長時間使用。"),
            P("IP16E-128-WHT", "iPhone 16e 128GB 白色", "iPhone 16e", 21900, 120,
                "入門款機型，保留主要功能，適合第一次使用 iPhone 的人。"),

            // ── Apple Watch
            P("AW10-42-BLK", "Apple Watch Series 10 42mm 黑色", "Apple Watch Series 10", 13400, 60,
                "輕薄錶身與大螢幕，支援健康與運動紀錄，42mm 適合較細的手腕。"),
            P("AW10-46-SLV", "Apple Watch Series 10 46mm 銀色", "Apple Watch Series 10", 14400, 60,
                "46mm 大錶面，閱讀通知更清楚。銀色鋁金屬錶殼。"),
            P("AWU2-49-BLK", "Apple Watch Ultra 2 49mm 黑色", "Apple Watch Ultra", 26900, 15,
                "堅固的鈦金屬錶殼與長效電池，適合戶外運動與潛水。"),
            P("AWSE-40-STR", "Apple Watch SE 40mm 星光色", "Apple Watch SE", 7900, 100,
                "入門款智慧手錶，提供通知、心率與活動紀錄等基本功能。"),
            P("AW9-41-OLD", "Apple Watch Series 9 41mm", "Apple Watch Series 9", 12900, 0,
                "已停售的上一代機型，僅供展示。", ProductStatus.Discontinued),

            // ── MacBook
            P("MBA13-M3-MID", "MacBook Air 13 吋 M3 午夜色", "MacBook Air", 35900, 40,
                "輕巧無風扇設計，適合文書、上課與外出攜帶。"),
            P("MBA15-M3-SLV", "MacBook Air 15 吋 M3 銀色", "MacBook Air", 42900, 30,
                "15 吋大螢幕的輕薄筆電，同時開多個視窗更方便。"),
            P("MBP14-M4-SBK", "MacBook Pro 14 吋 M4 太空黑", "MacBook Pro", 54900, 25,
                "高亮度螢幕與長效電池，適合程式開發與影像處理。"),
            P("MBP16-M4P-SLV", "MacBook Pro 16 吋 M4 Pro 銀色", "MacBook Pro", 84900, 8,
                "16 吋大螢幕與高效能晶片，適合專業剪輯與大型專案。數量有限。"),
            P("MBP14-M4M-SBK", "MacBook Pro 14 吋 M4 Max 太空黑", "MacBook Pro", 104900, 0,
                "頂規效能機型，目前缺貨。"),

            // ── iPad
            P("IPAD-128-BLU", "iPad 11 吋 128GB 藍色", "iPad", 11900, 150,
                "適合上網、看影片與學習的標準款平板。"),
            P("IPADA-M2-128-PUR", "iPad Air 11 吋 M2 128GB 紫色", "iPad Air", 19900, 70,
                "輕薄機身與高效能晶片，搭配觸控筆適合做筆記與繪圖。"),
            P("IPADP-M4-256-SBK", "iPad Pro 11 吋 M4 256GB 太空黑", "iPad Pro", 34900, 30,
                "高階螢幕與效能，適合專業繪圖與影片剪輯。"),
            P("IPADM-128-SGR", "iPad mini 128GB 太空灰", "iPad mini", 16900, 50,
                "小巧好握，單手就能閱讀電子書與瀏覽網頁。"),

            // ── AirPods
            P("APP2-USBC", "AirPods Pro 2 USB-C", "AirPods Pro", 7490, 300,
                "主動降噪與通透模式，充電盒使用 USB-C 接頭。"),
            P("AP4-ANC", "AirPods 4 主動降噪款", "AirPods", 5990, 200,
                "開放式設計的無線耳機，加入主動降噪功能。"),
            P("APM-MID", "AirPods Max 午夜色", "AirPods Max", 17990, 25,
                "耳罩式無線耳機，提供高品質音效與主動降噪。"),

            // ── Mac 桌上型
            P("IMAC24-M4-BLU", "iMac 24 吋 M4 藍色", "iMac", 44900, 20,
                "螢幕與主機合一的桌上型電腦，外型輕薄，適合家庭與辦公使用。"),
            P("MMINI-M4-256", "Mac mini M4 256GB", "Mac mini", 18900, 40,
                "小巧的桌上型主機，可自行搭配螢幕、鍵盤與滑鼠。"),
        ];
    }

    private static Product P(
        string id, string name, string series, decimal price, int stock, string description,
        ProductStatus status = ProductStatus.Active)
    {
        return new Product
        {
            ProductId = id,
            Name = name,
            Series = series,
            Description = description,
            Price = price,
            Stock = stock,
            Status = status,
        };
    }

    /// <summary>
    /// 預設帳號。只放 BCrypt 雜湊，不放明文（密碼見 README：demo／Mall-demo-7391、poor／Mall-poor-7391）。
    /// 雜湊以 PasswordHasher 相同參數預先計算（work factor 12，各自隨機 salt）。
    /// </summary>
    public static IEnumerable<User> Users()
    {
        return
        [
            new User
            {
                Username = "demo", DisplayName = "測試用戶",
                PasswordHash = "$2a$12$LMC99InmEwJXiWsMQjKF7elSjJj6KLpHEC221I0Z3ckssK1jCiS2W",
            },
            new User
            {
                Username = "poor", DisplayName = "餘額不足測試",
                PasswordHash = "$2a$12$dn5cRhVEVU0OBeojAwiFUeLoEv5juvC94LGS68yUcTAhJslWdF1pK",
            },
        ];
    }

    public static IEnumerable<Account> Accounts()
    {
        return
        [
            new Account { Username = "demo", Balance = 1_000_000m },
            new Account { Username = "poor", Balance = 1_000m },
        ];
    }
}
