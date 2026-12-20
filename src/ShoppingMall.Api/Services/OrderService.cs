using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using ShoppingMall.Api.Domain;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Infrastructure.Security;
using ShoppingMall.Api.Repositories;

namespace ShoppingMall.Api.Services;

/// <summary>建單結果。Replayed = true 表示同一把 Idempotency-Key 重送，回傳的是原訂單。</summary>
public sealed record CreateOrderResult(OrderResponse Order, bool Replayed);

/// <summary>
/// 訂單流程。
/// 鎖的規則：OrderValidator 與 Repository 都不取鎖，只有本類別取鎖。
/// </summary>
public sealed class OrderService
{
    private readonly IProductRepository _products;
    private readonly IAccountRepository _accounts;
    private readonly IOrderRepository _orders;
    private readonly OrderValidator _validator;
    private readonly ValidationTokenService _tokens;
    private readonly IdempotencyStore _idempotency;
    private readonly OrderIdGenerator _orderIds;
    private readonly KeyedLock _locks;
    private readonly TimeProvider _time;

    public OrderService(
        IProductRepository products,
        IAccountRepository accounts,
        IOrderRepository orders,
        OrderValidator validator,
        ValidationTokenService tokens,
        IdempotencyStore idempotency,
        OrderIdGenerator orderIds,
        KeyedLock locks,
        TimeProvider time)
    {
        _products = products;
        _accounts = accounts;
        _orders = orders;
        _validator = validator;
        _tokens = tokens;
        _idempotency = idempotency;
        _orderIds = orderIds;
        _locks = locks;
        _time = time;
    }

    public const string Currency = "TWD";

    private static readonly Regex OrderIdFormat = new(@"^ORD-[0-9]{8}-[0-9]{6}\z", RegexOptions.Compiled);

    public static string ProductLockKey(string productId)
    {
        return $"product:{productId}";
    }

    // ────────────────────────────── Step 2：檢核

    public async Task<ValidateOrderResponse> ValidateAsync(string user, ValidateOrderRequest req, CancellationToken ct)
    {
        var input = OrderInput.From(req.Items!, req.Recipient!, req.Remark);
        var account = GetAccount(user);

        // decimal 讀寫不是原子操作，讀餘額時短暫取得帳戶鎖（與 GET /api/account 相同）。
        // 檢核本身在鎖外執行：validate 只是「預檢」，真正的檢查在建單時的鎖內再做一次
        decimal balance;
        await using (await _locks.AcquireAsync(AccountService.LockKey(user), ct))
        {
            balance = account.Balance;
        }

        var check = _validator.Validate(input, balance);
        if (!check.IsValid) throw new BusinessException(check.Errors);

        var (token, expiresAt) = _tokens.Issue(user, check.Lines);

        var summary = new OrderSummary(
            check.Lines.Select(l => new OrderLineResponse(l.ProductId, l.Name, l.Quantity, l.UnitPrice, l.LineAmount)).ToList(),
            check.TotalAmount,
            Currency,
            balance,
            RecipientResponse.From(input.Recipient),
            input.Remark);
        return new ValidateOrderResponse(summary, token, expiresAt.UtcDateTime);
    }

    // ────────────────────────────── Step 3：建單

    public async Task<CreateOrderResult> CreateAsync(string user, CreateOrderRequest req, string idemKey, CancellationToken ct)
    {
        var input = OrderInput.From(req.Items!, req.Recipient!, req.Remark);
        var requestHash = RequestHash(input);
        var account = GetAccount(user);

        // 1. 冪等快速路徑：鎖外先查一次（重送通常在這裡就結束，不必排隊等鎖）
        if (_idempotency.TryGet(user, idemKey, out var cached))
            return Replay(cached, requestHash);

        // 2. 驗證 token：簽章、到期、使用者、明細（productId／quantity）。價格在鎖內比對
        if (!_tokens.TryVerify(req.ValidationToken, user, input.Items, out var payload))
            throw new ValidationExpiredException();

        // 3. 固定順序加鎖：先帳戶，再商品（去重、排序）。順序固定，兩張訂單就不會互相等待而死結；
        //    去重：明細重複時同一把鎖只取一次（SemaphoreSlim 不可重入，取兩次會卡死自己）
        var lockKeys = LockKeys(user, input.Items);

        // 離開 await using 時一定會釋放鎖，中途拋出例外也一樣
        await using (await _locks.AcquireAllAsync(lockKeys, ct))   // ct 只用於「等鎖」；拿到鎖之後不再中途取消
        {
            // 4. 冪等再查一次（double-check）：同一把 Key 同時送出兩次時，第二個請求在這裡拿到第一個的結果
            if (_idempotency.TryGet(user, idemKey, out cached))
                return Replay(cached, requestHash);

            // 5. 鎖內重新檢核（不信任 Step 2 的結果：這段時間庫存、餘額可能已被別人改變）
            var check = _validator.Validate(input, account.Balance);
            if (!check.IsValid) throw new BusinessException(check.Errors);
            if (!payload.PricesMatch(check.Lines)) throw new ValidationExpiredException();

            return Commit(user, idemKey, requestHash, input, check, account);
        }
    }

    /// <summary>
    /// 6. 實際扣庫存、扣餘額、建單、記錄冪等結果。呼叫端必須持有帳戶鎖與所有商品鎖，且檢核已通過。
    /// 先算好所有結果，再集中修改；修改步驟中不做可能失敗的操作 → 全有或全無。
    /// </summary>
    private CreateOrderResult Commit(
        string user, string idemKey, string requestHash, OrderInput input, OrderCheck check, Account account)
    {
        var now = _time.GetUtcNow();
        var order = new Order
        {
            OrderId = _orderIds.Next(now),
            Username = user,
            Items = check.Lines
                .Select(l => new OrderItem(l.ProductId, l.Name, l.Quantity, l.UnitPrice, l.LineAmount))
                .ToList(),
            TotalAmount = check.TotalAmount,
            Recipient = input.Recipient,
            Remark = input.Remark,
            CreatedAt = now,
            IdempotencyKey = idemKey,
        };
        var remaining = account.Balance - order.TotalAmount;

        if (!_orders.TryAdd(order))   // 唯一可能失敗的步驟放第一個：失敗時庫存、餘額都還沒動
            throw new InvalidOperationException("Duplicate order id");
        foreach (var line in check.Lines)
        {
            _products.TryGet(line.ProductId, out var product);
            product.Stock -= line.Quantity;
        }
        account.Balance = remaining;

        // 訂單已存進 _orders；這裡另外記住「這把 Key 的回傳結果」，重送時由 Replay 直接回傳
        var response = OrderResponse.From(order, remaining);
        _idempotency.Save(user, idemKey, new IdempotencyRecord(requestHash, response, now));
        return new CreateOrderResult(response, false);
    }

    // ────────────────────────────── 我的訂單

    /// <summary>使用者自己的訂單，由新到舊，分頁。使用者來自 token，不接受前端指定，所以看不到別人的。</summary>
    public PagedResponse<OrderListItemResponse> GetPage(string user, int page, int pageSize)
    {
        var orders = _orders.GetPageByUser(user, page, pageSize, out var totalItems);
        return PagedResponse<OrderListItemResponse>.From(orders, totalItems, page, pageSize, OrderListItemResponse.From);
    }

    // ────────────────────────────── 訂單詳細

    public OrderResponse Get(string user, string orderId)
    {
        if (!OrderIdFormat.IsMatch(orderId) || !_orders.TryGet(orderId, out var order))
            throw new NotFoundException(ErrorCodes.OrderNotFound);

        // 別人的訂單：回應與「不存在」完全相同，不洩漏訂單是否存在
        if (!string.Equals(order.Username, user, StringComparison.Ordinal))
            throw new NotFoundException(ErrorCodes.OrderNotFound);

        return OrderResponse.From(order);
    }

    // ────────────────────────────── 內部工具

    private Account GetAccount(string user)
    {
        return _accounts.TryGet(user, out var account) ? account : throw new NotFoundException(ErrorCodes.NotFound);
    }

    /// <summary>
    /// 帳戶鎖 + 商品鎖（去重、Ordinal 排序）。只為格式正確的代號加鎖：格式錯誤的明細檢核一定失敗，
    /// 不必為它建立鎖。明細列數不合法（0 或超過 10）時也不取商品鎖，檢核會直接回 INVALID_ITEMS。
    /// </summary>
    internal static List<string> LockKeys(string user, IReadOnlyList<OrderItemRequest?> items)
    {
        var keys = new List<string> { AccountService.LockKey(user) };
        if (items.Count is > 0 and <= OrderValidator.MaxItems)
        {
            keys.AddRange(items
                .Select(i => i?.ProductId)
                .Where(OrderValidator.IsValidProductId)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(id => ProductLockKey(id!)));
        }
        return keys;
    }

    /// <summary>
    /// 冪等比對用的請求雜湊：明細（依 productId 排序）+ 收件資料 + 備註（皆為整理後的值）。
    /// 不含 validationToken：重新檢核後 token 會變，但購買意圖相同。
    /// </summary>
    internal static string RequestHash(OrderInput input)
    {
        var canonical = new
        {
            items = input.Items
                .Select(i => new { p = i?.ProductId ?? "", q = i?.Quantity ?? 0 })
                .OrderBy(i => i.p, StringComparer.Ordinal).ThenBy(i => i.q)
                .ToList(),
            recipient = new { n = input.Recipient.Name, t = input.Recipient.Phone, a = input.Recipient.Address },
            remark = input.Remark,
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical)));
    }

    /// <summary>
    /// 重播：這把 Key 已經建過訂單，不再建單。
    /// 內容相同就回傳上次的結果（true 代表是重送），內容不同則拒絕（409）。
    /// </summary>
    private static CreateOrderResult Replay(IdempotencyRecord cached, string requestHash)
    {
        if (cached.RequestHash != requestHash) throw new IdempotencyConflictException();
        return new CreateOrderResult(cached.Response, true);
    }
}
