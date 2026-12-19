namespace ShoppingMall.Api.Infrastructure.Errors;

/// <summary>錯誤明細（統一錯誤格式的 errors[] 元素）。message 不得包含使用者輸入的原值。</summary>
public sealed record ApiError(string? Field, string Code, string Message);

/// <summary>
/// 可預期的錯誤。由 <see cref="GlobalExceptionHandler"/> 轉成統一錯誤格式，不記錄堆疊。
/// </summary>
public class AppException(int status, string code, string? detail = null, IReadOnlyList<ApiError>? errors = null)
    : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public string? Detail { get; } = detail;
    public IReadOnlyList<ApiError> Errors { get; } = errors ?? [];
}

/// <summary>業務檢核失敗（422）。只有一個錯誤時，最上層 code 即為該錯誤碼；多個時為 ORDER_VALIDATION_FAILED。</summary>
public sealed class BusinessException(IReadOnlyList<ApiError> errors)
    : AppException(
        StatusCodes.Status422UnprocessableEntity,
        errors.Count == 1 ? errors[0].Code : ErrorCodes.OrderValidationFailed,
        $"有 {errors.Count} 個項目未通過檢核",
        errors);

public sealed class NotFoundException(string code) : AppException(StatusCodes.Status404NotFound, code);

public sealed class IdempotencyConflictException()
    : AppException(StatusCodes.Status409Conflict, ErrorCodes.IdempotencyConflict);

public sealed class ValidationExpiredException()
    : AppException(StatusCodes.Status422UnprocessableEntity, ErrorCodes.ValidationExpired);

/// <summary>登入相關錯誤（401／429）。</summary>
public sealed class AuthException(string code)
    : AppException(
        code == ErrorCodes.AccountLocked ? StatusCodes.Status429TooManyRequests : StatusCodes.Status401Unauthorized,
        code);
