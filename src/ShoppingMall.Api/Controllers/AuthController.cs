using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ShoppingMall.Api.Infrastructure;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Services;

namespace ShoppingMall.Api.Controllers;

[Route("api/auth")]
[Consumes("application/json")]
public sealed class AuthController(AuthService auth) : ApiControllerBase
{
    /// <summary>登入。失敗一律回 401 INVALID_CREDENTIALS；連續失敗 5 次鎖定 5 分鐘，期間回 429 ACCOUNT_LOCKED。</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitSetup.Login)]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    public ActionResult<LoginResponse> Login(LoginRequest request) => auth.Login(request);
}
