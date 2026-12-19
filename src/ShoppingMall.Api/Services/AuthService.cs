using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Infrastructure.Security;
using ShoppingMall.Api.Logging;
using ShoppingMall.Api.Repositories;

namespace ShoppingMall.Api.Services;

/// <summary>登入。</summary>
public sealed class AuthService(
    IUserRepository users,
    LoginAttemptTracker attempts,
    JwtTokenService tokens,
    IAuditLogger audit)
{
    public LoginResponse Login(LoginRequest request)
    {
        var username = request.Username!;
        var password = request.Password!;

        // 1. 鎖定期間：正確密碼也拒絕
        if (attempts.IsLocked(username, out _))
        {
            audit.Write(new AuditEvent("AUTH_LOGIN_FAILED", false, LogMask.User(username), ErrorCodes.AccountLocked));
            throw new AuthException(ErrorCodes.AccountLocked);
        }

        // 2. 帳號不存在也做一次雜湊比對，回應時間與帳號存在時接近（防帳號列舉）
        var exists = users.TryGet(username, out var user);
        var valid = PasswordHasher.Verify(password, exists ? user.PasswordHash : PasswordHasher.DummyHash) && exists;

        if (!valid)
        {
            var failures = attempts.RegisterFailure(username, out var lockedUntil);
            audit.Write(new AuditEvent("AUTH_LOGIN_FAILED", false, LogMask.User(username), ErrorCodes.InvalidCredentials,
                new Dictionary<string, object?> { ["Failures"] = failures }));
            if (lockedUntil is not null)
                audit.Write(new AuditEvent("AUTH_ACCOUNT_LOCKED", false, LogMask.User(username), ErrorCodes.AccountLocked,
                    new Dictionary<string, object?> { ["LockedUntil"] = lockedUntil }));

            // 不區分「帳號不存在」或「密碼錯誤」，訊息與狀態碼完全相同
            throw new AuthException(ErrorCodes.InvalidCredentials);
        }

        attempts.Reset(username);
        audit.Write(new AuditEvent("AUTH_LOGIN_SUCCESS", true, user.Username));

        return new LoginResponse(
            tokens.Create(user.Username), "Bearer", tokens.ExpiresInSeconds,
            new UserInfo(user.Username, user.DisplayName));
    }
}
