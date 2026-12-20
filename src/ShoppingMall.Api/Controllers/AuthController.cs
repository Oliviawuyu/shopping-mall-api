using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ShoppingMall.Api.Infrastructure;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Services;

namespace ShoppingMall.Api.Controllers;

[Route("api/auth")]
public sealed class AuthController : ApiControllerBase
{
    private readonly AuthService _auth;

    public AuthController(AuthService auth)
    {
        _auth = auth;
    }

    /// <summary>登入。失敗一律回 401 INVALID_CREDENTIALS；連續失敗 5 次鎖定 5 分鐘，期間回 429 ACCOUNT_LOCKED。</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitSetup.Login)]
    public ResponseData<LoginResponse> Login(LoginRequest request)
    {
        var login = _auth.Login(request);
        return new ResponseData<LoginResponse>(login);
    }
}
