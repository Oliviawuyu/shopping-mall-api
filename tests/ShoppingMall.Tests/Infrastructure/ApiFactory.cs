using System.ComponentModel.DataAnnotations;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Infrastructure.Security;

namespace ShoppingMall.Tests.Infrastructure;

/// <summary>
/// 整合測試用的應用程式。環境為 Testing（不開 Swagger），
/// 以設定注入測試用金鑰，並額外載入只存在於測試組件的 <see cref="TestOnlyController"/>。
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    public static string NewKey(int bytes = 32)
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes));
    }

    protected virtual string EnvironmentName
    {
        get { return "Testing"; }
    }

    protected virtual string? JwtKey { get; } = NewKey();
    protected virtual string? HmacKey { get; } = NewKey();

    /// <summary>一般測試把限流調得很高，避免誤觸；限流測試（RateLimitTests）再調低。</summary>
    protected virtual int RateLimitPerMinute
    {
        get { return 10_000; }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        // 最後加入的設定來源優先：會蓋過開發者電腦上的環境變數（Jwt__Key 等），測試結果不受本機設定影響
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = JwtKey,
            ["Validation:HmacKey"] = HmacKey,
            ["RateLimit:LoginPerMinute"] = RateLimitPerMinute.ToString(),
        }));
        builder.ConfigureServices(s => s.AddControllers().AddApplicationPart(typeof(TestOnlyController).Assembly));
    }

    /// <summary>
    /// 已登入的 client：直接以應用程式的 JwtTokenService 簽發 Token（不經過登入 API，
    /// 避免每個測試都做一次約 0.3 秒的 BCrypt 比對，也不會觸發登入失敗鎖定）。
    /// </summary>
    public HttpClient CreateAuthenticatedClient(string username = "demo")
    {
        var client = CreateClient();
        var token = Services.GetRequiredService<JwtTokenService>().Create(username);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}

/// <summary>以真正的 Kestrel 啟動（.NET 10 UseKestrel），用於驗證 Kestrel 的請求大小上限（413）。</summary>
public sealed class KestrelApiFactory : ApiFactory
{
    public KestrelApiFactory()
    {
        UseKestrel(0);
    }
}

/// <summary>測試專用端點：產生各種錯誤以驗證統一回應格式。</summary>
[ApiController]
[AllowAnonymous]   // 測試錯誤格式用，不需登入
[Route("api/__test")]
public sealed class TestOnlyController : ControllerBase
{
    public const string SecretMessage = "internal secret /Users/someone/path";

    [HttpGet("throw")]
    public IActionResult Throw()
    {
        throw new InvalidOperationException(SecretMessage);
    }

    [HttpGet("business")]
    public IActionResult Business()
    {
        throw new BusinessException(
        [
            new ApiError("items[1].quantity", ErrorCodes.OutOfStock, "庫存不足"),
            new ApiError("recipient.phone", ErrorCodes.InvalidRecipient, "手機格式不正確"),
        ]);
    }

    [HttpPost("echo")]
    public IActionResult Echo(EchoRequest request)
    {
        return Ok(request);
    }
}

public sealed class EchoRequest
{
    [Required] public List<EchoItem>? Items { get; set; }

    // 刻意宣告為非 nullable：驗證關閉隱含 [Required] 後，空字串不會被回成 400
    public string Name { get; set; } = "";

    [StringLength(200)] public string? Remark { get; set; }
}

public sealed class EchoItem
{
    public string? ProductId { get; set; }
    public int Quantity { get; set; }
}
