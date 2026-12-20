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
    /// <summary>把 Repository 取出的一頁資料轉成回應格式，並計算總頁數。</summary>
    /// <param name="pageItems">這一頁的資料（不是全部）。</param>
    /// <param name="totalItems">全部資料的筆數。</param>
    /// <param name="map">每一筆要怎麼轉成回應的格式。</param>
    public static PagedResponse<T> From<TSource>(
        IReadOnlyList<TSource> pageItems, int totalItems, int page, int pageSize, Func<TSource, T> map)
    {
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalItems / (double)pageSize));
        return new PagedResponse<T>(pageItems.Select(map).ToList(), page, pageSize, totalItems, totalPages);
    }
}
