namespace ShoppingMall.Api.Domain;

public sealed class User
{
    public required string Username { get; init; }
    public required string DisplayName { get; init; }

    /// <summary>BCrypt 雜湊（見 PasswordHasher），不存明文密碼。</summary>
    public required string PasswordHash { get; init; }
}
