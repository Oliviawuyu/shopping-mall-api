using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ShoppingMall.Api.Domain;
using ShoppingMall.Api.Infrastructure.Security;
using ShoppingMall.Api.Infrastructure;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Repositories;
using ShoppingMall.Api.Services;
using ShoppingMall.Tests.Infrastructure;

namespace ShoppingMall.Tests;

/// <summary>
/// 金鑰缺漏、過短或兩把相同 → 拒絕啟動。
/// 例外：Development 完全沒設定時自動產生臨時金鑰（審閱者 clone 後可直接執行）。
///
/// 錯誤訊息的內容直接對「金鑰設定」本身測試（結果確定）。透過整個應用程式啟動時，
/// app.Run() 失敗後會在 finally 釋放 host，WebApplicationFactory 有時拿到的是 ObjectDisposedException
/// 而不是原本的錯誤（時間競爭），所以整合測試只驗證「啟動失敗」，不檢查訊息。
/// </summary>
public sealed class SecretKeysTests
{
    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "ShoppingMall.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static SecretKeys Resolve(string? jwt, string? hmac, string environment = "Testing")
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = jwt,
            ["Validation:HmacKey"] = hmac,
        }).Build();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .AddSingleton<IHostEnvironment>(new FakeEnvironment(environment))
            .AddLogging();
        services.AddSecretKeys();
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<SecretKeys>>().Value;
    }

    public static TheoryData<string?, string?, string> BadKeys()
    {
        var good = ApiFactory.NewKey();
        return new()
        {
            { null, ApiFactory.NewKey(), "Jwt:Key" },
            { ApiFactory.NewKey(), "", "Validation:HmacKey" },
            { ApiFactory.NewKey(16), ApiFactory.NewKey(), "Jwt:Key" },
            { "not base64!!", ApiFactory.NewKey(), "Jwt:Key" },
            { good, good, "不可相同" },
        };
    }

    [Theory]
    [MemberData(nameof(BadKeys))]
    public void InvalidKeys_AreRejected_WithoutLeakingValues(string? jwt, string? hmac, string expectedMessage)
    {
        var ex = Assert.Throws<OptionsValidationException>(() => Resolve(jwt, hmac));
        Assert.Contains(expectedMessage, ex.Message);
        if (jwt is { Length: > 0 }) Assert.DoesNotContain(jwt, ex.Message);   // 錯誤訊息不洩漏金鑰
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void NonDevelopment_WithoutKeys_IsRejected(string environment)
    {
        var ex = Assert.Throws<OptionsValidationException>(() => Resolve(null, null, environment));
        Assert.Contains("Jwt:Key", ex.Message);
        Assert.Contains("Validation:HmacKey", ex.Message);
    }

    [Fact]
    public void Development_WithoutKeys_GeneratesDistinctTemporaryKeys()
    {
        var keys = Resolve(null, "", "Development");
        Assert.Equal(SecretKeys.MinKeyBytes, keys.JwtKey.Length);
        Assert.Equal(SecretKeys.MinKeyBytes, keys.ValidationHmacKey.Length);
        Assert.False(keys.JwtKey.AsSpan().SequenceEqual(keys.ValidationHmacKey));
    }

    [Fact]
    public void Development_GeneratedKeys_AreTheSameEverywhereInOneApp()
    {
        // 啟動檢查用 IOptionsMonitor、程式碼用 IOptions，兩者各自建立設定；
        // 自動產生的金鑰必須只產生一次，否則簽發 token 與驗證 token 可能用到不同的金鑰
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton<IHostEnvironment>(new FakeEnvironment("Development"))
            .AddLogging();
        services.AddSecretKeys();
        using var provider = services.BuildServiceProvider();

        var fromMonitor = provider.GetRequiredService<IOptionsMonitor<SecretKeys>>().CurrentValue;
        var fromOptions = provider.GetRequiredService<IOptions<SecretKeys>>().Value;

        Assert.Equal(fromMonitor.JwtKey, fromOptions.JwtKey);
        Assert.Equal(fromMonitor.ValidationHmacKey, fromOptions.ValidationHmacKey);
    }

    [Fact]
    public void Development_WithInvalidKey_IsStillRejected()
    {
        // 有設定但寫錯（過短），即使是 Development 也不自動替換，避免掩蓋設定錯誤
        var ex = Assert.Throws<OptionsValidationException>(
            () => Resolve(ApiFactory.NewKey(16), ApiFactory.NewKey(), "Development"));
        Assert.Contains("Jwt:Key", ex.Message);
    }

    [Fact]
    public void ConfiguredKeys_AreUsedAsIs()
    {
        var jwt = ApiFactory.NewKey();
        var keys = Resolve(jwt, ApiFactory.NewKey(), "Development");
        Assert.Equal(Convert.FromBase64String(jwt), keys.JwtKey);
    }
}

/// <summary>整合：金鑰不合格時整個應用程式無法啟動（ValidateOnStart）。</summary>
public sealed class StartupTests
{
    private sealed class KeyFactory(string? jwt, string? hmac, string environment) : ApiFactory
    {
        protected override string EnvironmentName
        {
            get { return environment; }
        }

        protected override string? JwtKey
        {
            get { return jwt; }
        }

        protected override string? HmacKey
        {
            get { return hmac; }
        }
    }

    [Theory]
    [InlineData("Testing")]
    [InlineData("Production")]
    public void WithoutKeys_ApplicationFailsToStart(string environment)
    {
        using var factory = new KeyFactory(null, null, environment);
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public void Development_WithoutKeys_StartsNormally()
    {
        using var factory = new KeyFactory(null, null, "Development");
        using var client = factory.CreateClient();
        Assert.NotNull(client);
    }
}

public sealed class SeedAndRepositoryTests
{
    [Fact]
    public void Seed_MatchesSpec()
    {
        var repo = new InMemoryProductRepository(SeedData.Products());
        var all = repo.GetPage(1, 100, out var totalItems);

        Assert.Equal(27, totalItems);
        Assert.Equal(27, all.Count);
        Assert.Equal(27, all.Select(p => p.ProductId).Distinct().Count());
        Assert.All(all, p => Assert.True(OrderValidator.IsValidProductId(p.ProductId), p.ProductId));
        Assert.True(repo.TryGet("IP16PM-1T-TIT", out var max));
        Assert.Equal(54900m, max.Price);
        Assert.Equal(20, max.Stock);
        Assert.True(repo.TryGet("IP13-128-OLD", out var old));
        Assert.Equal(ProductStatus.Discontinued, old.Status);
        Assert.All(all, p => Assert.DoesNotContain("<", p.Description));
    }

    [Fact]
    public void ProductLookup_IsCaseSensitive()
    {
        // 大小寫不同視為不存在，避免兩把鎖保護同一庫存
        var repo = new InMemoryProductRepository(SeedData.Products());
        Assert.False(repo.TryGet("ip16p-256-blk", out _));
    }

    [Fact]
    public void Accounts_MatchSpec()
    {
        var repo = new InMemoryAccountRepository(SeedData.Accounts());
        Assert.True(repo.TryGet("demo", out var demo));
        Assert.Equal(1_000_000m, demo.Balance);
        Assert.True(repo.TryGet("poor", out var poor));
        Assert.Equal(1_000m, poor.Balance);
    }

    [Theory]
    [InlineData("$.items[1].quantity", "items[1].quantity")]
    [InlineData("Items[1].Quantity", "items[1].quantity")]
    [InlineData("Recipient.Name", "recipient.name")]
    [InlineData("$", null)]
    [InlineData("", null)]
    public void ModelStateKey_IsNormalized(string key, string? expected)
    {
        Assert.Equal(expected, ModelStateErrors.ToFieldName(key));
    }
}
