using System.Collections.Concurrent;
using ShoppingMall.Api.Dtos;

namespace ShoppingMall.Api.Services;

/// <summary>
/// 一筆冪等紀錄（建單成功後才會存）。
/// </summary>
/// <param name="RequestHash">
/// 請求內容的「指紋」（SHA-256 雜湊）：明細（依商品代號排序）＋ 收件資料 ＋ 備註，不含 validationToken。
/// 用來判斷「同一把 Key 送來的內容是否和第一次相同」；只存指紋，不必保存整份請求。
/// </param>
/// <param name="Response">當時回傳的訂單。同 Key 同內容重送時，直接回傳它，不再建單。</param>
/// <param name="CreatedAt">建立時間，用來判斷是否已超過保留期限（24 小時）。</param>
public sealed record IdempotencyRecord(string RequestHash, OrderResponse Response, DateTimeOffset CreatedAt);

/// <summary>
/// 冪等紀錄的保管箱：防止同一張訂單因連點、網路重送而被建立兩次。
///
/// 運作方式：前端每次下單產生一個 UUID 當作 Idempotency-Key（像掛號信的號碼），重送時帶同一個。
/// 後端建單前先查這裡：
///   - 沒有紀錄            → 正常建單，成功後 Save
///   - 有紀錄、內容相同    → 不再建單，回傳原訂單（Idempotent-Replayed: true）
///   - 有紀錄、內容不同    → 409 IDEMPOTENCY_CONFLICT（同一個號碼不能下不同的單）
///
/// 和訂單資料（InMemoryOrderRepository）的差別：兩者都在記憶體，但用途不同。
///   - 訂單資料：模擬資料庫，用訂單編號或使用者查詢，供「我的訂單」使用，不會過期。
///   - 這裡：記住「這把 Key 上次回傳了什麼」，只在建單時防重複使用，24 小時後過期（訂單仍然存在）。
///   重送時直接回傳這裡的結果、不重查訂單，因為結果含「當時扣款後的餘額」，事後無法從訂單算回來。
///
/// 設計重點：
///   - 以「使用者 + Key」為範圍：不同使用者剛好用到同一把 Key，也不會拿到對方的訂單（避免洩漏他人資料）。
///   - 只記錄「成功建立」的訂單：失敗（如庫存不足）不記錄，使用者修正後可用同一把 Key 再送。
///   - 保留 24 小時。簡化：過期紀錄在讀取時才移除，不另外跑背景清除。
///   - 本類別本身不取鎖；「鎖外查一次、取得帳戶鎖後再查一次（double-check）」由 OrderService 負責。
///
/// 註冊為 Singleton：整個應用程式共用同一份紀錄。資料在記憶體中，重啟即消失；
/// 多台主機時需改放 Redis 等共用儲存，每台主機才看得到同一份紀錄；
/// 並在資料庫的訂單表對「使用者 + Key」加上唯一索引，即使紀錄遺失也不會建立第二張訂單。
/// </summary>
public sealed class IdempotencyStore
{
    private readonly TimeProvider _time;   // 測試可用假時間快轉 24 小時

    public IdempotencyStore(TimeProvider time)
    {
        _time = time;
    }

    /// <summary>紀錄保留期限。</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromHours(24);

    // ConcurrentDictionary：多個請求同時讀寫也安全的字典（一般 Dictionary 同時寫入可能損壞）。
    // 鑰匙是 (使用者, Key) 的組合；字串比較預設區分大小寫（Key 在進來時已統一轉成小寫）。
    private readonly ConcurrentDictionary<(string User, string Key), IdempotencyRecord> _records = new();

    /// <summary>
    /// 查詢這位使用者的這把 Key 是否已建過訂單。找到且未過期回傳 true；沒有或已過期回傳 false。
    /// </summary>
    public bool TryGet(string user, string key, out IdempotencyRecord record)
    {
        if (_records.TryGetValue((user, key), out record!))
        {
            // 24 小時內：有效
            if (_time.GetUtcNow() - record.CreatedAt < Ttl) return true;

            // 已過期：順手刪掉，當作沒有紀錄。
            // 刪除時連「讀到的這一筆」一起比對（KeyValuePair）：若此時剛好有人寫入了新紀錄，
            // 內容不同就不會被刪，避免誤刪新的紀錄。
            _records.TryRemove(KeyValuePair.Create((user, key), record));
        }
        record = null!;
        return false;
    }

    /// <summary>
    /// 儲存建單成功的結果。
    /// 呼叫端必須持有該使用者的帳戶鎖：同一把 Key 並行送出時，第二個請求取得鎖後再 TryGet，
    /// 才能保證看到第一個請求存入的紀錄，而不會重複建單。
    /// </summary>
    public void Save(string user, string key, IdempotencyRecord record)
    {
        _records[(user, key)] = record;
    }
}
