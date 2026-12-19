using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using ShoppingMall.Api.Infrastructure.Security;
using ShoppingMall.Api.Services;
using ShoppingMall.Tests.Infrastructure;

namespace ShoppingMall.Tests;

/// <summary>登入、JWT、預設需登入。</summary>
public sealed class AuthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Login = "/api/auth/login";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record LoginResult(string AccessToken, string TokenType, int ExpiresIn, LoginUser User);
    private sealed record LoginUser(string Username, string DisplayName);

    [Fact]
    public async Task Login_WithCorrectPassword_ReturnsToken_ThatWorks()
    {
        var client = factory.CreateClient();
        var res = await client.PostAsJsonAsync(Login, new { username = "demo", password = "Demo@1234" });

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<LoginResult>(Json);
        Assert.NotNull(body);
        Assert.Equal("Bearer", body.TokenType);
        Assert.Equal(3600, body.ExpiresIn);
        Assert.Equal(new LoginUser("demo", "測試用戶"), body.User);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.AccessToken);
        var account = await client.GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal("demo", account.GetProperty("username").GetString());
        Assert.Equal(1_000_000m, account.GetProperty("availableBalance").GetDecimal());
    }

    [Fact]
    public async Task WrongPassword_And_UnknownUser_LookIdentical()
    {
        // 防帳號列舉：狀態碼、錯誤碼、訊息完全相同
        var client = factory.CreateClient();
        var wrongPassword = await client.PostAsJsonAsync(Login, new { username = "demo", password = "nope" });
        var unknownUser = await client.PostAsJsonAsync(Login, new { username = "ghost-a", password = "nope" });

        var a = await ProblemAssert.IsProblem(wrongPassword, 401, "INVALID_CREDENTIALS");
        var b = await ProblemAssert.IsProblem(unknownUser, 401, "INVALID_CREDENTIALS");
        Assert.Equal((a.Status, a.Code, a.Title, a.Detail), (b.Status, b.Code, b.Title, b.Detail));
        Assert.Empty(a.Errors);
        Assert.Empty(b.Errors);
        Assert.Equal("帳號或密碼錯誤", a.Title);
    }

    [Fact]
    public async Task MissingPassword_Returns400()
    {
        var res = await factory.CreateClient().PostAsJsonAsync(Login, new { username = "demo" });
        var problem = await ProblemAssert.IsProblem(res, 400, "VALIDATION_FAILED");
        Assert.Equal(["password"], problem.Errors.Select(e => e.Field));
    }

    [Theory]
    [InlineData("/api/products")]
    [InlineData("/api/account")]
    [InlineData("/api/does-not-exist")]   // 未登入時不洩漏路由是否存在
    public async Task WithoutToken_Returns401(string url)
    {
        var res = await factory.CreateClient().GetAsync(url);
        await ProblemAssert.IsProblem(res, 401, "UNAUTHORIZED");
        Assert.Equal("Bearer", res.Headers.WwwAuthenticate.Single().Scheme);
    }

    [Fact]
    public async Task ExpiredToken_Returns401_TokenExpired()
    {
        // JWT 有效期由 IdentityModel 以真實時鐘驗證，所以直接簽發一張 2 小時前（已過期）的 Token
        var past = new FakeTimeProvider(DateTimeOffset.UtcNow.AddHours(-2));
        var service = new JwtTokenService(
            factory.Services.GetRequiredService<IOptions<JwtSettings>>(),
            factory.Services.GetRequiredService<IOptions<SecretKeys>>(),
            past);

        var res = await GetWithToken("/api/products", service.Create("demo"));
        await ProblemAssert.IsProblem(res, 401, "TOKEN_EXPIRED");
    }

    [Fact]
    public async Task TamperedToken_Returns401()
    {
        var token = factory.Services.GetRequiredService<JwtTokenService>().Create("demo");
        var parts = token.Split('.');
        // 把 payload 的 sub 改成 poor，簽章不變 → 簽章驗證失敗
        var payload = Base64Url(Encoding.UTF8.GetString(FromBase64Url(parts[1])).Replace("\"demo\"", "\"poor\""));
        var res = await GetWithToken("/api/account", $"{parts[0]}.{payload}.{parts[2]}");
        await ProblemAssert.IsProblem(res, 401, "UNAUTHORIZED");
    }

    [Fact]
    public async Task AlgNoneToken_Returns401()
    {
        var header = Base64Url("""{"alg":"none","typ":"JWT"}""");
        var payload = Base64Url($$"""{"sub":"demo","iss":"ShoppingMall.Api","aud":"ShoppingMall.Web","exp":{{DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()}}}""");
        var res = await GetWithToken("/api/account", $"{header}.{payload}.");
        await ProblemAssert.IsProblem(res, 401, "UNAUTHORIZED");
    }

    [Fact]
    public async Task TokenSignedWithAnotherKey_Returns401()
    {
        var otherKeys = Options.Create(new SecretKeys { JwtKey = new byte[32], ValidationHmacKey = new byte[32] });
        var forged = new JwtTokenService(
            factory.Services.GetRequiredService<IOptions<JwtSettings>>(), otherKeys, TimeProvider.System);
        var res = await GetWithToken("/api/account", forged.Create("demo"));
        await ProblemAssert.IsProblem(res, 401, "UNAUTHORIZED");
    }

    [Fact]
    public async Task Account_UsesUserFromToken()
    {
        var account = await factory.CreateAuthenticatedClient("poor").GetFromJsonAsync<JsonElement>("/api/account");
        Assert.Equal("poor", account.GetProperty("username").GetString());
        Assert.Equal(1_000m, account.GetProperty("availableBalance").GetDecimal());
        Assert.Equal("TWD", account.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task Products_ReturnsList_WithoutDescription()
    {
        var products = await factory.CreateAuthenticatedClient().GetFromJsonAsync<JsonElement[]>("/api/products");
        Assert.NotNull(products);
        Assert.Equal(6, products.Length);
        Assert.All(products, p => Assert.False(p.TryGetProperty("description", out _)));

        var old = products.Single(p => p.GetProperty("productId").GetString() == "IP13-128-OLD");
        Assert.Equal("DISCONTINUED", old.GetProperty("status").GetString());
        Assert.Equal(18900m, old.GetProperty("price").GetDecimal());
    }

    private async Task<HttpResponseMessage> GetWithToken(string url, string token)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await factory.CreateClient().SendAsync(req);
    }

    private static string Base64Url(string s) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}

/// <summary>登入失敗鎖定。每個測試用新的應用程式，避免鎖定狀態互相影響。</summary>
public sealed class LoginLockoutTests
{
    [Theory]
    [InlineData("poor", "Poor@1234")]       // 存在的帳號
    [InlineData("ghost-b", "whatever")]    // 不存在的帳號也套用相同規則（避免從 429 判斷帳號是否存在）
    public async Task FiveFailures_LockAccount_EvenForCorrectPassword(string username, string correctPassword)
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        for (var i = 1; i <= LoginAttemptTracker.MaxFailures; i++)
        {
            var res = await client.PostAsJsonAsync("/api/auth/login", new { username, password = "wrong" });
            await ProblemAssert.IsProblem(res, 401, "INVALID_CREDENTIALS");
        }

        var locked = await client.PostAsJsonAsync("/api/auth/login", new { username, password = correctPassword });
        await ProblemAssert.IsProblem(locked, 429, "ACCOUNT_LOCKED");
    }

    [Fact]
    public void Lock_ExpiresAfterFiveMinutes_AndCountRestarts()
    {
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-12-18T00:00:00Z"));
        var tracker = new LoginAttemptTracker(time);

        for (var i = 0; i < LoginAttemptTracker.MaxFailures; i++)
            tracker.RegisterFailure("demo", out _);
        Assert.True(tracker.IsLocked("demo", out _));

        time.Advance(TimeSpan.FromMinutes(5));
        Assert.False(tracker.IsLocked("demo", out _));
        Assert.Equal(1, tracker.RegisterFailure("demo", out var lockedUntil));
        Assert.Null(lockedUntil);
    }

    [Fact]
    public void SuccessfulLogin_ResetsCount()
    {
        var tracker = new LoginAttemptTracker(new FakeTimeProvider());
        for (var i = 0; i < LoginAttemptTracker.MaxFailures - 1; i++)
            tracker.RegisterFailure("demo", out _);

        tracker.Reset("demo");
        Assert.Equal(1, tracker.RegisterFailure("demo", out _));
    }
}

public sealed class PasswordHasherTests
{
    [Fact]
    public void HashThenVerify()
    {
        var hash = PasswordHasher.Hash("S3cret!");
        Assert.StartsWith("$2a$12$", hash);   // BCrypt，work factor 12
        Assert.True(PasswordHasher.Verify("S3cret!", hash));
        Assert.False(PasswordHasher.Verify("s3cret!", hash));
        Assert.NotEqual(hash, PasswordHasher.Hash("S3cret!"));   // 每次 salt 不同
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-hash")]
    [InlineData("$2a$12$tooshort")]
    [InlineData("PBKDF2-SHA256$600000$AAAA$AAAA")]
    public void MalformedHash_IsRejected(string encoded) => Assert.False(PasswordHasher.Verify("x", encoded));

    [Fact]
    public void SeedUsers_MatchDocumentedPasswords()
    {
        var users = ShoppingMall.Api.Infrastructure.SeedData.Users().ToDictionary(u => u.Username);
        Assert.True(PasswordHasher.Verify("Demo@1234", users["demo"].PasswordHash));
        Assert.True(PasswordHasher.Verify("Poor@1234", users["poor"].PasswordHash));
    }
}

public sealed class KeyedLockTests
{
    [Fact]
    public async Task SameKey_IsMutuallyExclusive_AndEntriesAreRemoved()
    {
        var locks = new KeyedLock();
        var counter = 0;

        await Task.WhenAll(Enumerable.Range(0, 200).Select(async _ =>
        {
            await using (await locks.AcquireAsync("account:demo"))
            {
                var read = counter;
                await Task.Yield();   // 故意讓出執行緒：沒有鎖的話，這裡一定會有更新遺失
                counter = read + 1;
            }
        }));

        Assert.Equal(200, counter);
        Assert.Equal(0, locks.Count);   // 參考計數歸零後移除，不會累積
    }

    [Fact]
    public async Task CancelledWait_DoesNotLeak()
    {
        var locks = new KeyedLock();
        var held = await locks.AcquireAsync("k");

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => locks.AcquireAsync("k", cts.Token));

        await held.DisposeAsync();
        Assert.Equal(0, locks.Count);
    }

    [Fact]
    public async Task AcquireAll_ReleasesEverything_WhenCancelledHalfway()
    {
        var locks = new KeyedLock();
        var blocker = await locks.AcquireAsync("b");

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => locks.AcquireAllAsync(["a", "b"], cts.Token));

        // "a" 已在失敗時釋放，可以立即再取得
        await using (await locks.AcquireAsync("a", new CancellationTokenSource(TimeSpan.FromSeconds(1)).Token)) { }
        await blocker.DisposeAsync();
        Assert.Equal(0, locks.Count);
    }
}
