using Microsoft.AspNetCore.Mvc;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Services;

namespace ShoppingMall.Api.Controllers;

[Route("api/account")]
public sealed class AccountController : ApiControllerBase
{
    private readonly AccountService _accounts;

    public AccountController(AccountService accounts)
    {
        _accounts = accounts;
    }

    /// <summary>目前登入者的可用餘額，以 Token 內的帳號為準。</summary>
    [HttpGet]
    public async Task<ResponseData<AccountResponse>> Get(CancellationToken ct)
    {
        var account = await _accounts.GetAsync(CurrentUser, ct);
        return new ResponseData<AccountResponse>(account);
    }
}
