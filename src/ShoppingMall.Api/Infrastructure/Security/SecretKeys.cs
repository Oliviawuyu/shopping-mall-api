using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace ShoppingMall.Api.Infrastructure.Security;

/// <summary>
/// 兩把金鑰（Base64，解碼後 ≥ 32 bytes，且彼此不同）。只從環境變數讀取（Jwt__Key、Validation__HmacKey）；
/// 設定檔只放空值，不進版控。
/// </summary>
public sealed class SecretKeys
{
    public const int MinKeyBytes = 32;

    public byte[] JwtKey { get; set; } = [];
    public byte[] ValidationHmacKey { get; set; } = [];
}

public static class SecretKeysSetup
{
    /// <summary>
    /// 啟動時檢查（ValidateOnStart）：缺漏、過短或兩把相同就拒絕啟動（fail fast）。錯誤訊息不包含金鑰內容。
    /// 例外：Development 環境「完全沒設定」的金鑰，自動產生隨機的臨時金鑰（只存在記憶體），
    /// 讓審閱者 clone 後直接 dotnet run。資料本來就在記憶體，重啟後需重新登入，金鑰跟著換掉沒有額外影響。
    /// 有設定但格式錯誤、過短或兩把相同，不論環境一律拒絕啟動。
    /// 設定在建立 Options 時才從 DI 的 IConfiguration 讀取，整合測試注入的金鑰也會生效。
    /// </summary>
    public static IServiceCollection AddSecretKeys(this IServiceCollection services)
    {
        // 自動產生的金鑰「每個應用程式只產生一次」：啟動檢查（ValidateOnStart）與實際使用（IOptions）
        // 會各自建立一份設定，若每次都重新產生，同一個程式裡會出現兩組不同的金鑰
        var generated = new ConcurrentDictionary<string, byte[]>();

        services.AddOptions<SecretKeys>()
            .Configure<IConfiguration, IHostEnvironment, ILoggerFactory>((keys, config, env, loggerFactory) =>
            {
                var log = loggerFactory.CreateLogger(typeof(SecretKeys));
                keys.JwtKey = Resolve(config["Jwt:Key"], "Jwt:Key", env, log, generated);
                keys.ValidationHmacKey = Resolve(config["Validation:HmacKey"], "Validation:HmacKey", env, log, generated);
            })
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<SecretKeys>, SecretKeysValidator>();
        return services;
    }

    private static byte[] Resolve(
        string? value, string name, IHostEnvironment env, ILogger log, ConcurrentDictionary<string, byte[]> generated)
    {
        if (string.IsNullOrWhiteSpace(value) && env.IsDevelopment())
        {
            return generated.GetOrAdd(name, _ =>
            {
                log.LogWarning(
                    "未設定 {KeyName}，已自動產生開發用臨時金鑰（重啟後失效）。正式環境請以環境變數或機密管理服務設定",
                    name);
                return RandomNumberGenerator.GetBytes(SecretKeys.MinKeyBytes);
            });
        }
        return Decode(value);
    }

    private static byte[] Decode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return [];
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { return []; }
    }

    private sealed class SecretKeysValidator : IValidateOptions<SecretKeys>
    {
        public ValidateOptionsResult Validate(string? name, SecretKeys keys)
        {
            var failures = new List<string>();
            if (keys.JwtKey.Length < SecretKeys.MinKeyBytes)
                failures.Add("Jwt:Key 缺漏、不是 Base64，或長度不足 32 bytes");
            if (keys.ValidationHmacKey.Length < SecretKeys.MinKeyBytes)
                failures.Add("Validation:HmacKey 缺漏、不是 Base64，或長度不足 32 bytes");
            if (failures.Count == 0 && keys.JwtKey.AsSpan().SequenceEqual(keys.ValidationHmacKey))
                failures.Add("Jwt:Key 與 Validation:HmacKey 不可相同");

            if (failures.Count == 0) return ValidateOptionsResult.Success;
            failures.Add("請以環境變數 Jwt__Key、Validation__HmacKey 設定（Base64，至少 32 bytes，兩把不同），詳見 README");
            return ValidateOptionsResult.Fail(failures);
        }
    }
}
