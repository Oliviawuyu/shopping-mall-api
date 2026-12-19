using Microsoft.AspNetCore.Mvc;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Repositories;

namespace ShoppingMall.Api.Controllers;

[Route("api/products")]
public sealed class ProductsController(IProductRepository products) : ApiControllerBase
{
    public const int DefaultPageSize = 9;   // 前端 3×3 格狀
    public const int MaxPageSize = 50;      // 上限：避免一次要求大量資料拖慢伺服器

    /// <summary>
    /// 商品清單，分頁。需登入。
    /// - page：預設 1；小於 1 視為 1；超過總頁數回傳空的 items
    /// - pageSize：預設 9；小於 1 視為 9；超過 50 視為 50
    /// - 不是整數（如 page=abc、page=1.5）：400 VALIDATION_FAILED（由模型繫結處理）
    /// 參數不合理時「調整成合理的值」而不是回錯誤：分頁參數常來自網址，寬鬆處理對使用者較友善。
    /// </summary>
    [HttpGet]
    public PagedResponse<ProductResponse> GetPage([FromQuery] int page = 1, [FromQuery] int pageSize = DefaultPageSize)
    {
        page = Math.Max(1, page);
        pageSize = pageSize < 1 ? DefaultPageSize : Math.Min(pageSize, MaxPageSize);

        return PagedResponse<ProductResponse>.From(products.GetAll(), page, pageSize, ProductResponse.From);
    }
}
