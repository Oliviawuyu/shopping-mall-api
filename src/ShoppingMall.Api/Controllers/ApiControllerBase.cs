using Microsoft.AspNetCore.Mvc;

namespace ShoppingMall.Api.Controllers;

[ApiController]
public abstract class ApiControllerBase : ControllerBase
{
    /// <summary>
    /// 目前登入的使用者，一律取自 Token（sub），不接受前端傳入。
    /// FallbackPolicy 保證進到需要登入的 Action 時一定有值。
    /// </summary>
    protected string CurrentUser
    {
        get
        {
            return User.Identity?.Name
                ?? throw new InvalidOperationException("Authenticated user has no name claim");
        }
    }
}
