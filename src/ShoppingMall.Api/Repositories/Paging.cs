namespace ShoppingMall.Api.Repositories;

/// <summary>從記憶體的清單取出一頁，商品與訂單共用。改用資料庫時，換成 SQL 查詢的 Skip／Take。</summary>
internal static class Paging
{
    /// <param name="ordered">已排好順序的清單。順序固定，換頁時才不會漏看或重複。</param>
    /// <param name="page">頁碼，從 1 開始。超過總頁數時回傳空清單。</param>
    /// <param name="pageSize">每頁筆數。</param>
    public static IReadOnlyList<T> TakePage<T>(IReadOnlyList<T> ordered, int page, int pageSize)
    {
        // 用 long 計算要跳過幾筆：page 很大時（例如 2,000,000,000），int 相乘會溢位變成負數
        var skip = (long)(page - 1) * pageSize;
        if (skip >= ordered.Count) return [];

        return ordered.Skip((int)skip).Take(pageSize).ToList();
    }
}
