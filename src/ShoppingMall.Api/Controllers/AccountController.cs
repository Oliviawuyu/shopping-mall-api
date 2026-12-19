using Microsoft.AspNetCore.Mvc;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Services;

namespace ShoppingMall.Api.Controllers;

[Route("api/account")]
public sealed class AccountController(AccountService accounts) : ApiControllerBase
{
    /// <summary>目前登入者的可用餘額，以 Token 內的帳號為準。</summary>
    [HttpGet]
    public Task<AccountResponse> Get(CancellationToken ct) => accounts.GetAsync(CurrentUser, ct);
}
