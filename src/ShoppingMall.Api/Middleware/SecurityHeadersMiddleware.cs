namespace ShoppingMall.Api.Middleware;

/// <summary>
/// 安全標頭。在每個回應加上幾個 HTTP 標頭，請瀏覽器啟用內建的防護。
/// 這些標頭不影響 API 的功能，而是告訴瀏覽器「處理這個回應時要遵守哪些限制」，
/// 用來降低 XSS、點擊劫持（Clickjacking）、資料外洩等風險。
/// </summary>
public sealed class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext ctx)
    {
        // 為什麼用 OnStarting，而不是在這裡直接寫入標頭？
        // OnStarting 是「回應即將送出的前一刻」才執行的回呼。
        // 如果後面的程式拋出例外，例外處理中介層會先呼叫 Response.Clear() 清掉所有已設定的標頭，
        // 再寫入 500 錯誤回應。若在這裡直接寫入，標頭會被清掉，500 回應就沒有安全標頭；
        // 用 OnStarting 則是在清除之後才寫入，所以包含錯誤回應在內的每個回應都會帶到。
        ctx.Response.OnStarting(() =>
        {
            var h = ctx.Response.Headers;

            // 禁止瀏覽器「猜」內容類型（MIME sniffing）。
            // 有些瀏覽器會無視 Content-Type，自己看內容猜它是什麼；攻擊者可藉此讓一段 JSON 被當成 HTML 或 JavaScript 執行。
            // nosniff：Content-Type 寫什麼就是什麼，不准猜。
            h.XContentTypeOptions = "nosniff";

            // 禁止本站的回應被放進別人網站的 <iframe>。
            // 防「點擊劫持」：攻擊者把我們的頁面做成透明 iframe 疊在假按鈕上，騙使用者點到真正的操作。
            // DENY：任何網站（包含自己）都不能用 iframe 嵌入。
            h.XFrameOptions = "DENY";

            // 從本站點連結到其他網站時，不要帶上 Referer 標頭（不告訴對方「使用者是從哪個網址來的」）。
            // 網址裡可能有訂單編號等資訊，不應外洩給第三方網站。
            h["Referrer-Policy"] = "no-referrer";

            // 禁止瀏覽器與中間的代理伺服器快取回應。
            // API 回應含有餘額、訂單、收件人姓名電話地址等個資；若被快取，共用電腦的下一位使用者
            // 可能用「上一頁」看到前一個人的資料，或資料被存在代理伺服器上。
            h.CacheControl = "no-store";

            // 內容安全政策（CSP）：限制瀏覽器可以從哪裡載入腳本、圖片、樣式等資源。
            // API 只回傳 JSON，不應該被當成網頁顯示，所以設定成最嚴格：
            //   default-src 'none'        任何資源都不准載入、任何腳本都不准執行
            //                             （萬一 JSON 被瀏覽器當成 HTML 開啟，也無法執行其中的 <script>）
            //   frame-ancestors 'none'    不能被任何網站嵌入（X-Frame-Options 的新版寫法，兩個都設以相容舊瀏覽器）
            // 只套用在 /api：開發用的 Swagger UI 是網頁，需要載入自己的腳本與樣式，套用會無法顯示。
            // 前端網頁（Angular）的 CSP 由前端 repo 的靜態伺服器負責，規則不同。
            if (ctx.Request.Path.StartsWithSegments("/api"))
                h.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

            return Task.CompletedTask;
        });

        // 先登記好 OnStarting，再把請求交給下一個中介層處理
        return _next(ctx);
    }
}
