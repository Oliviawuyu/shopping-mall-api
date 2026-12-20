using System.Text.Json;
using System.Text.Json.Serialization;
using ShoppingMall.Api.Infrastructure;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Infrastructure.Security;
using ShoppingMall.Api.Middleware;
using ShoppingMall.Api.Repositories;
using ShoppingMall.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ── Kestrel：請求大小上限 10 KB、移除 Server 標頭
builder.WebHost.ConfigureKestrel(o =>
{
    o.Limits.MaxRequestBodySize = 10 * 1024;
    o.AddServerHeader = false;
});

// ── 例外 → 統一回應格式（ResponseData）
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// ── Controllers 與 JSON 嚴格解析
builder.Services
    .AddControllers(o =>
        // Nullable 開啟時，非 nullable 的 string 會被當成 [Required] 且拒絕空字串（→ 400）；
        // 關閉後「缺少／空白」交給業務檢核回 422
        o.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true)
    .AddJsonOptions(o =>
    {
        var json = o.JsonSerializerOptions;
        json.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow; // 未知欄位 → 400
        json.NumberHandling = JsonNumberHandling.Strict;                    // "quantity": "2" → 400
        json.AllowDuplicateProperties = false;                              // 重複欄位 → 400
        json.Encoder = ErrorWriter.Encoder;                                 // 中文不轉成 \uXXXX
        json.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper));
    })
    .ConfigureApiBehaviorOptions(o =>
    {
        o.InvalidModelStateResponseFactory = ModelStateErrors.ToResponse;   // 400 改用統一回應格式
        o.SuppressMapClientErrors = true;                                   // 415 等不用框架的格式，交給 UseStatusCodePages
    });

// ── 設定與安全
builder.Services.AddSecretKeys();
builder.Services.AddJwtAuthentication(builder.Configuration);   // JWT 驗證 + 預設全部需登入
builder.Services.AddFrontendCors(builder.Configuration);
builder.Services.AddApiRateLimiting();                          // 限流：login（依 IP）
builder.Services.AddOpenApi(o => o.AddDocumentTransformer<BearerSecurityTransformer>());

// ── Singleton：整個程式只建立一個，所有請求共用
// 時鐘：取得現在時間都透過它，測試時可換成假時鐘快轉
builder.Services.AddSingleton(TimeProvider.System);

// 資料：存在物件的記憶體裡，必須共用同一個，否則每個請求看到的庫存、餘額、訂單都不同（重啟後恢復初始值）
builder.Services.AddSingleton<IProductRepository>(_ => new InMemoryProductRepository(SeedData.Products()));   // 商品與庫存
builder.Services.AddSingleton<IAccountRepository>(_ => new InMemoryAccountRepository(SeedData.Accounts()));   // 帳戶餘額
builder.Services.AddSingleton<IUserRepository>(_ => new InMemoryUserRepository(SeedData.Users()));            // 登入帳號
builder.Services.AddSingleton<IOrderRepository, InMemoryOrderRepository>();                                   // 訂單（一開始是空的）

// 共用狀態：同樣必須共用同一個才有效
builder.Services.AddSingleton<KeyedLock>();               // 帳戶鎖、商品鎖：防止超賣與重複扣款
builder.Services.AddSingleton<LoginAttemptTracker>();     // 登入失敗次數與帳號鎖定
builder.Services.AddSingleton<IdempotencyStore>();        // 已處理過的 Idempotency-Key：防止重複下單
builder.Services.AddSingleton<OrderIdGenerator>();        // 訂單編號流水號

// 沒有自己的狀態，共用一個即可，不必每個請求重建
builder.Services.AddSingleton<ValidationTokenService>();  // 簽發、驗證檢核 token
builder.Services.AddSingleton<OrderValidator>();          // 訂單的 8 項檢核規則

// ── 業務邏輯（Scoped）
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<OrderService>();

var app = builder.Build();

// ── 中介層順序
app.UseMiddleware<CorrelationIdMiddleware>();   // 1. 最外層：之後所有日誌與錯誤回應都有 CorrelationId
app.UseExceptionHandler(_ => { });               // 2. 例外 → 統一回應格式（實際處理在 GlobalExceptionHandler）
app.UseStatusCodePages(context =>                // 3. 框架產生、沒有內容的 404／405／415 補上統一回應格式
{
    var http = context.HttpContext;
    var status = http.Response.StatusCode;
    return ErrorWriter.WriteAsync(http, status, ErrorCodes.FromStatus(status));
});
if (!app.Environment.IsDevelopment())
{
    // 本機開發用 HTTP（資料不會離開電腦，也不必準備憑證）；其他環境一律要求 HTTPS
    app.UseHsts();              // 告訴瀏覽器：之後只能用 HTTPS 連線
    app.UseHttpsRedirection();  // 用 HTTP 連進來就轉到 HTTPS
}
app.UseMiddleware<SecurityHeadersMiddleware>();  // 4. 安全標頭
app.UseCors(CorsSetup.PolicyName);               // 5. 在驗證、限流之前；預檢請求在此結束

if (app.Environment.IsDevelopment())
{
    // Swagger UI 是靜態頁面（不是端點），放在驗證之前，否則會被「預設全部需登入」擋下
    app.UseSwaggerUI(o =>
    {
        o.SwaggerEndpoint("/openapi/v1.json", "ShoppingMall API v1");
        o.RoutePrefix = "swagger";
    });
}

// 6. 驗證身分（Authentication）：確認「你是誰」
//    讀取 Authorization 標頭的 JWT，檢查簽章、發行者、對象、有效期限；通過後把使用者資訊放進 HttpContext.User。
//    注意：這一步「不會擋人」。沒帶 token 或 token 無效，只是被當成「未登入」繼續往下走，由第 8 步決定要不要擋。
app.UseAuthentication();

// 7. 限流（Rate Limiting）：同一來源短時間內請求太多次就回 429
//    目前只有登入 API 套用（依 IP，每分鐘 10 次），其他 API 不限流。
//    放在驗證之後：之後若要加「依使用者計數」的規則，這裡才知道是哪個使用者。
//    放在授權之前：未登入的大量請求也會被計數與限制，不會先全部進到後面的檢查。
//    （.NET 會自動在管線最前面做路由比對，所以這裡已經知道請求要去哪支 API、該套用哪條規則）
app.UseRateLimiter();

// 8. 檢查權限（Authorization）：確認「你能不能進這支 API」
//    預設規則（FallbackPolicy，見 JwtSetup）：所有 API 都需要登入，只有標示 [AllowAnonymous] 的例外。
//    需要登入卻沒有有效 token → 回 401（token 過期回 TOKEN_EXPIRED，其他回 UNAUTHORIZED，皆為統一回應格式）。
//    順序必須在 UseAuthentication 之後：要先知道你是誰，才能判斷你能不能進。
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();           // /openapi/v1.json；FallbackPolicy 下需明確允許匿名
    // 開發時打開根目錄 http://localhost:5001/ 直接導向 Swagger（否則根目錄不存在、未登入會回 401）
    app.MapGet("/", () => Results.Redirect("/swagger")).AllowAnonymous().ExcludeFromDescription();
}

app.MapControllers();

app.Run();
