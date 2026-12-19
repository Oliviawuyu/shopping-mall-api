using System.ComponentModel.DataAnnotations;

namespace ShoppingMall.Api.Dtos;

/// <summary>
/// 帳號、密碼為必填（缺少或空白 → 400）。密碼上限 72 字：BCrypt 只使用前 72 bytes。
/// </summary>
public sealed record LoginRequest(
    [Required, StringLength(64)] string? Username,
    [Required, StringLength(72)] string? Password);

public sealed record LoginResponse(string AccessToken, string TokenType, int ExpiresIn, UserInfo User);

public sealed record UserInfo(string Username, string DisplayName);

public sealed record AccountResponse(string Username, decimal AvailableBalance, string Currency);
