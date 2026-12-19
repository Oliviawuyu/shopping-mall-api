using System.Collections.Concurrent;

namespace ShoppingMall.Api.Services;

/// <summary>
/// 登入失敗 5 次，鎖定 5 分鐘。以帳號計算；不存在的帳號也套用相同規則，避免從 429 判斷帳號是否存在。
/// 簡化：IP 的暴力嘗試由 login 限流（每 IP 每分鐘 10 次）處理，不另外以 IP 鎖定。
/// 以 AddOrUpdate 原子更新計數（不可先讀再寫）。
/// </summary>
public sealed class LoginAttemptTracker(TimeProvider time)
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);

    private sealed record State(int Failures, DateTimeOffset? LockedUntil);

    private readonly ConcurrentDictionary<string, State> _states = new(StringComparer.Ordinal);

    public bool IsLocked(string username, out DateTimeOffset lockedUntil)
    {
        lockedUntil = default;
        if (_states.TryGetValue(username, out var s) && s.LockedUntil is { } until && until > time.GetUtcNow())
        {
            lockedUntil = until;
            return true;
        }
        return false;
    }

    /// <summary>記錄一次失敗，回傳累計次數；達到上限時開始鎖定（lockedUntil 有值）。</summary>
    public int RegisterFailure(string username, out DateTimeOffset? lockedUntil)
    {
        var now = time.GetUtcNow();
        var state = _states.AddOrUpdate(
            username,
            _ => new State(1, null),
            (_, s) =>
            {
                // 鎖定已過期：從頭計算
                var failures = s.LockedUntil is { } until && until <= now ? 1 : s.Failures + 1;
                return new State(failures, failures >= MaxFailures ? now + LockDuration : null);
            });
        lockedUntil = state.LockedUntil;
        return state.Failures;
    }

    public void Reset(string username) => _states.TryRemove(username, out _);
}
