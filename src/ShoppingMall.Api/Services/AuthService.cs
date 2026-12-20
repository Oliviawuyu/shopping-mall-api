using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Infrastructure.Security;
using ShoppingMall.Api.Repositories;

namespace ShoppingMall.Api.Services;

/// <summary>登入。</summary>
public sealed class AuthService
{
    private readonly IUserRepository _users;
    private readonly LoginAttemptTracker _attempts;
    private readonly JwtTokenService _tokens;

    public AuthService(IUserRepository users, LoginAttemptTracker attempts, JwtTokenService tokens)
    {
        _users = users;
        _attempts = attempts;
        _tokens = tokens;
    }

    public LoginResponse Login(LoginRequest request)
    {
        var username = request.Username!;
        var password = request.Password!;

        // 1. 鎖定期間：正確密碼也拒絕
        if (_attempts.IsLocked(username, out _))
            throw new AuthException(ErrorCodes.AccountLocked);

        // 2. 帳號不存在也做一次雜湊比對，回應時間與帳號存在時接近（防帳號列舉）
        var exists = _users.TryGet(username, out var user);
        var valid = PasswordHasher.Verify(password, exists ? user.PasswordHash : PasswordHasher.DummyHash) && exists;

        if (!valid)
        {
            _attempts.RegisterFailure(username, out _);

            // 不區分「帳號不存在」或「密碼錯誤」，訊息與狀態碼完全相同
            throw new AuthException(ErrorCodes.InvalidCredentials);
        }

        _attempts.Reset(username);

        return new LoginResponse(
            _tokens.Create(user.Username), "Bearer", _tokens.ExpiresInSeconds,
            new UserInfo(user.Username, user.DisplayName));
    }
}
