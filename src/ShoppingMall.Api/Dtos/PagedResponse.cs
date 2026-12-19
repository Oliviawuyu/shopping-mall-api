namespace ShoppingMall.Api.Dtos;

/// <summary>
/// 分頁回應：這一頁的資料，加上前端顯示頁碼需要的資訊。
/// </summary>
/// <param name="Items">這一頁的資料；頁碼超過總頁數時為空陣列。</param>
/// <param name="Page">實際使用的頁碼（從 1 開始；傳入小於 1 的值會被調整成 1）。</param>
/// <param name="PageSize">實際使用的每頁筆數（超過上限會被調整成上限）。</param>
/// <param name="TotalItems">全部資料的筆數。</param>
/// <param name="TotalPages">總頁數（至少為 1，方便前端顯示「第 1 / 1 頁」）。</param>
public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalItems, int TotalPages)
{
    /// <summary>從「已依固定順序排好」的完整清單切出一頁。</summary>
    public static PagedResponse<T> From<TSource>(
        IReadOnlyList<TSource> all, int page, int pageSize, Func<TSource, T> map)
    {
        var totalPages = Math.Max(1, (int)Math.Ceiling(all.Count / (double)pageSize));

        // 用 long 計算要跳過幾筆：page 很大時（例如 2,000,000,000），int 相乘會溢位變成負數
        var skip = (long)(page - 1) * pageSize;
        var items = skip >= all.Count
            ? []
            : all.Skip((int)skip).Take(pageSize).Select(map).ToList();

        return new PagedResponse<T>(items, page, pageSize, all.Count, totalPages);
    }
}
