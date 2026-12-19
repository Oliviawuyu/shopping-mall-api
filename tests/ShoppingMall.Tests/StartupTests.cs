using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ShoppingMall.Api.Domain;
using ShoppingMall.Api.Infrastructure.Security;
using ShoppingMall.Api.Infrastructure;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Repositories;
using ShoppingMall.Tests.Infrastructure;

namespace ShoppingMall.Tests;

/// <summary>
/// 金鑰缺漏、過短或兩把相同 → 拒絕啟動。
/// 例外：Development 完全沒設定時自動產生臨時金鑰（審閱者 clone 後可直接執行）。
/// </summary>
public sealed class StartupTests
{
    private sealed class KeyFactory(string? jwt, string? hmac, string environment = "Testing") : ApiFactory
    {
        protected override string EnvironmentName => environment;
        protected override string? JwtKey => jwt;
        protected override string? HmacKey => hmac;
    }

    [Fact]
    public void Development_WithoutKeys_GeneratesDistinctTemporaryKeys()
    {
        using var factory = new KeyFactory(null, "", "Development");
        using var client = factory.CreateClient();

        var keys = factory.Services.GetRequiredService<IOptions<SecretKeys>>().Value;
        Assert.Equal(SecretKeys.MinKeyBytes, keys.JwtKey.Length);
        Assert.Equal(SecretKeys.MinKeyBytes, keys.ValidationHmacKey.Length);
        Assert.False(keys.JwtKey.AsSpan().SequenceEqual(keys.ValidationHmacKey));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void NonDevelopment_WithoutKeys_PreventStartup(string environment)
    {
        using var factory = new KeyFactory(null, null, environment);
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Jwt:Key", ex.ToString());
    }

    [Fact]
    public void Development_WithInvalidKey_StillPreventsStartup()
    {
        // 有設定但寫錯（過短），即使是 Development 也不自動替換，避免掩蓋設定錯誤
        using var factory = new KeyFactory(ApiFactory.NewKey(16), ApiFactory.NewKey(), "Development");
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Jwt:Key", ex.ToString());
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
    public void InvalidKeys_PreventStartup(string? jwt, string? hmac, string expectedMessage)
    {
        using var factory = new KeyFactory(jwt, hmac);
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var message = ex.ToString();
        Assert.Contains(expectedMessage, message);
        if (jwt is { Length: > 0 }) Assert.DoesNotContain(jwt, message);   // 錯誤訊息不洩漏金鑰
    }

    [Fact]
    public void ValidKeys_StartNormally()
    {
        using var factory = new ApiFactory();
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
        var all = repo.GetAll();

        Assert.Equal(6, all.Count);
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
    public void ModelStateKey_IsNormalized(string key, string? expected) =>
        Assert.Equal(expected, ModelStateErrors.ToFieldName(key));
}
