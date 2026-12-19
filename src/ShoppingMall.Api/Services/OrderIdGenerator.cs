using System.Collections.Concurrent;
using System.Runtime.CompilerServices;

namespace ShoppingMall.Api.Services;

/// <summary>
/// 訂單編號 ORD-yyyyMMdd-NNNNNN。
/// - 日期以台灣時間（UTC+8，無日光節約時間）計算。
/// - 每個日期各自一個計數器，以 Interlocked.Increment 遞增：多執行緒同時呼叫也不會重複，且不需要加鎖。
/// - 換日時自然從 1 開始，不需要「歸零」（歸零本身難以做到原子）。
/// 作業假設單日不超過 999,999 筆。
/// </summary>
public sealed class OrderIdGenerator
{
    private static readonly TimeSpan TaiwanOffset = TimeSpan.FromHours(8);

    private readonly ConcurrentDictionary<string, StrongBox<int>> _counters = new(StringComparer.Ordinal);

    public string Next(DateTimeOffset now)
    {
        var date = now.ToOffset(TaiwanOffset).ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        var counter = _counters.GetOrAdd(date, _ => new StrongBox<int>(0));
        var seq = Interlocked.Increment(ref counter.Value);
        return $"ORD-{date}-{seq:D6}";
    }
}
