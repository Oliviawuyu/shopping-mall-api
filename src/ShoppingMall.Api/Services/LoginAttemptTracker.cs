using System.Collections.Concurrent;

namespace ShoppingMall.Api.Services;

/// <summary>
/// 登入失敗 5 次，鎖定 5 分鐘。以帳號計算；不存在的帳號也套用相同規則，避免從 429 判斷帳號是否存在。
/// 簡化：IP 的暴力嘗試由 login 限流（每 IP 每分鐘 10 次）處理，不另外以 IP 鎖定。
/// 以 AddOrUpdate 更新次數，同時有多個登入請求也不會少算（說明見 RegisterFailure）。
/// </summary>
public sealed class LoginAttemptTracker
{
    private readonly TimeProvider _time;

    public LoginAttemptTracker(TimeProvider time)
    {
        _time = time;
    }

    public const int MaxFailures = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);

    private sealed record State(int Failures, DateTimeOffset? LockedUntil);

    private readonly ConcurrentDictionary<string, State> _states = new(StringComparer.Ordinal);

    public bool IsLocked(string username, out DateTimeOffset lockedUntil)
    {
        lockedUntil = default;
        if (_states.TryGetValue(username, out var s) && s.LockedUntil is { } until && until > _time.GetUtcNow())
        {
            lockedUntil = until;
            return true;
        }
        return false;
    }

    /// <summary>記錄一次失敗，回傳累計次數；達到上限時開始鎖定（lockedUntil 有值）。</summary>
    public int RegisterFailure(string username, out DateTimeOffset? lockedUntil)
    {
        var now = _time.GetUtcNow();

        // AddOrUpdate：找這個帳號的失敗紀錄，沒有就執行 FirstFailure 新增，有就執行 NextFailure 更新，
        // 最後回傳更新後的紀錄。
        //
        // 為什麼不用「先讀出來、加 1、再存回去」？
        //   兩個請求同時讀到 2 次，各自加 1 都存成 3，就少算一次（正確是 4），攻擊者能多試幾次密碼。
        //
        // AddOrUpdate 怎麼避免少算？
        //   1. 讀出舊值（例如 2 次）
        //   2. 用舊值算出新值（3 次）
        //   3. 存入前比對：現在的值還是舊值 → 存入；已經被別人改過 → 丟掉新值，回到步驟 1 重算
        //   「比對＋存入」由 .NET 內部的鎖保護，中間不會有人插隊。
        //
        // 注意：因為可能重算，下面兩個方法可能執行不只一次，裡面只能做計算，不要寫日誌或修改其他資料。
        var state = _states.AddOrUpdate(username, FirstFailure, NextFailure);
        lockedUntil = state.LockedUntil;
        return state.Failures;

        // 第一次失敗：次數是 1，不鎖定
        State FirstFailure(string name)
        {
            return new State(1, null);
        }

        // 之前失敗過：次數加 1，達到上限就鎖定
        State NextFailure(string name, State old)
        {
            var failures = old.Failures + 1;

            // 之前的鎖定已經過期：從 1 重新計算
            if (old.LockedUntil != null && old.LockedUntil <= now)
            {
                failures = 1;
            }

            if (failures >= MaxFailures)
            {
                return new State(failures, now + LockDuration);
            }
            return new State(failures, null);
        }
    }

    public void Reset(string username)
    {
        _states.TryRemove(username, out _);
    }
}
