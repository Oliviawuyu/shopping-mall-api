namespace ShoppingMall.Api.Infrastructure.Security;

/// <summary>
/// 依 key 分開的非同步鎖。例如 "account:demo"、"product:IP16P-256-BLK" 各一把。
/// - 使用 SemaphoreSlim(1, 1)：可以 await，不會卡住執行緒。注意它不可重入，同一請求不能重複取得同一把鎖。
/// - 參考計數：沒有人持有或等待時，從字典移除，避免鎖物件無限累積（記憶體洩漏）。
/// </summary>
public sealed class KeyedLock
{
    private sealed class Entry
    {
        public readonly SemaphoreSlim Semaphore = new(1, 1);
        public int RefCount;
    }

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>目前字典中的鎖數量（測試用，驗證用完會被移除）。</summary>
    public int Count
    {
        get { lock (_entries) return _entries.Count; }
    }

    public async Task<IAsyncDisposable> AcquireAsync(string key, CancellationToken ct = default)
    {
        Entry entry;
        lock (_entries)
        {
            if (!_entries.TryGetValue(key, out entry!))
            {
                entry = new Entry();
                _entries[key] = entry;
            }
            entry.RefCount++;   // 等待中也算一個參考，避免等待時被移除
        }

        try
        {
            await entry.Semaphore.WaitAsync(ct);
        }
        catch
        {
            Unreference(key, entry);   // 等待被取消：沒拿到鎖，只減少參考
            throw;
        }

        return new Releaser(this, key, entry);
    }

    /// <summary>
    /// 依「傳入的順序」逐一取得多把鎖；釋放時反序釋放。呼叫端負責排序與去重（固定順序才不會死結）。
    /// 中途失敗（例如取消）時，已取得的鎖會全部釋放。
    /// </summary>
    public async Task<IAsyncDisposable> AcquireAllAsync(IReadOnlyList<string> keys, CancellationToken ct = default)
    {
        var held = new List<IAsyncDisposable>(keys.Count);
        try
        {
            foreach (var key in keys)
                held.Add(await AcquireAsync(key, ct));
        }
        catch
        {
            await ReleaseAllAsync(held);
            throw;
        }
        return new MultiReleaser(held);
    }

    private void Unreference(string key, Entry entry)
    {
        lock (_entries)
        {
            if (--entry.RefCount == 0)
                _entries.Remove(key);
        }
    }

    private static async ValueTask ReleaseAllAsync(List<IAsyncDisposable> held)
    {
        for (var i = held.Count - 1; i >= 0; i--)
            await held[i].DisposeAsync();
    }

    private sealed class Releaser(KeyedLock owner, string key, Entry entry) : IAsyncDisposable
    {
        private int _disposed;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                entry.Semaphore.Release();
                owner.Unreference(key, entry);
            }
            return ValueTask.CompletedTask;
        }
    }

    private sealed class MultiReleaser(List<IAsyncDisposable> held) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            return ReleaseAllAsync(held);
        }
    }
}
