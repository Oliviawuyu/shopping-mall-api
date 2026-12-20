using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ShoppingMall.Api.Infrastructure.Errors;

namespace ShoppingMall.Api.Infrastructure.Security;

public sealed class JwtSettings
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "";
    public string Audience { get; set; } = "";

    /// <summary>簡化：不做 Refresh Token，Access Token 有效 60 分鐘。</summary>
    public int AccessTokenMinutes { get; set; } = 60;
}

/// <summary>簽發 Access Token。只放必要 claim（sub、jti、iat、exp），不放敏感資料。</summary>
public sealed class JwtTokenService
{
    private readonly IOptions<JwtSettings> _settings;
    private readonly IOptions<SecretKeys> _keys;
    private readonly TimeProvider _time;

    public JwtTokenService(IOptions<JwtSettings> settings, IOptions<SecretKeys> keys, TimeProvider time)
    {
        _settings = settings;
        _keys = keys;
        _time = time;
    }

    private readonly JsonWebTokenHandler _handler = new();

    public int ExpiresInSeconds
    {
        get { return _settings.Value.AccessTokenMinutes * 60; }
    }

    public string Create(string username)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _settings.Value.Issuer,
            Audience = _settings.Value.Audience,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, username),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            ]),
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(_settings.Value.AccessTokenMinutes),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(_keys.Value.JwtKey), SecurityAlgorithms.HmacSha256),
        });
    }
}

public static class JwtSetup
{
    /// <summary>JWT 嚴格驗證與預設全部需登入。</summary>
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<JwtSettings>()
            .Bind(config.GetSection(JwtSettings.Section))
            .Validate(s => s.Issuer.Length > 0 && s.Audience.Length > 0 && s.AccessTokenMinutes is > 0 and <= 120,
                "Jwt:Issuer、Jwt:Audience 必填，Jwt:AccessTokenMinutes 需為 1～120")
            .ValidateOnStart();
        services.AddSingleton<JwtTokenService>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // 金鑰在建立 Options 時才讀取（與 SecretKeys 相同），整合測試注入的金鑰也會生效
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtSettings>, IOptions<SecretKeys>>((o, settings, keys) =>
            {
                o.MapInboundClaims = false;   // 保留原始 claim 名稱（sub）
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = settings.Value.Issuer,
                    ValidateAudience = true,
                    ValidAudience = settings.Value.Audience,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(1),
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(keys.Value.JwtKey),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],   // 禁止 alg 被降級（含 none）
                    NameClaimType = JwtRegisteredClaimNames.Sub,       // User.Identity.Name = 帳號
                };
                o.Events = new JwtBearerEvents
                {
                    // 預設 401 沒有 body，改成統一回應格式；過期與其他錯誤分開，前端可據以提示
                    OnChallenge = async ctx =>
                    {
                        ctx.HandleResponse();
                        ctx.Response.Headers.WWWAuthenticate = "Bearer";
                        var code = ctx.AuthenticateFailure is SecurityTokenExpiredException
                            ? ErrorCodes.TokenExpired
                            : ErrorCodes.Unauthorized;
                        await ErrorWriter.WriteAsync(ctx.HttpContext, StatusCodes.Status401Unauthorized, code);
                    },
                };
            });

        // 預設所有端點都需要登入；只有明確加上 [AllowAnonymous] 的端點例外
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        return services;
    }
}
