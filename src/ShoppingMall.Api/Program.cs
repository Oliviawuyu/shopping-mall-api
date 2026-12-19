using System.Text.Json;
using System.Text.Json.Serialization;
using ShoppingMall.Api.Infrastructure;
using ShoppingMall.Api.Infrastructure.Errors;
using ShoppingMall.Api.Infrastructure.Security;
using ShoppingMall.Api.Logging;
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

// ── 統一錯誤格式（必須在 AddControllers 之前，見 ProblemDetailsSetup）
builder.Services.AddUnifiedProblemDetails();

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
        json.Encoder = ProblemDetailsSetup.Encoder;                         // 中文不轉成 \uXXXX
        json.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper));
    })
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = ModelStateErrors.ToResponse);

// ── 設定與安全
builder.Services.AddSecretKeys();
builder.Services.AddJwtAuthentication(builder.Configuration);   // JWT 驗證 + 預設全部需登入
builder.Services.AddFrontendCors(builder.Configuration);
builder.Services.AddOpenApi(o => o.AddDocumentTransformer<BearerSecurityTransformer>());
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<IAuditLogger, AuditLogger>();

// ── 時間與記憶體資料（Singleton：承載記憶體資料）
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IProductRepository>(_ => new InMemoryProductRepository(SeedData.Products()));
builder.Services.AddSingleton<IAccountRepository>(_ => new InMemoryAccountRepository(SeedData.Accounts()));
builder.Services.AddSingleton<IUserRepository>(_ => new InMemoryUserRepository(SeedData.Users()));
builder.Services.AddSingleton<KeyedLock>();
builder.Services.AddSingleton<LoginAttemptTracker>();

// ── 業務邏輯（Scoped）
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<AccountService>();

var app = builder.Build();

// ── 中介層順序
app.UseMiddleware<CorrelationIdMiddleware>();   // 1. 最外層：之後所有日誌與錯誤回應都有 CorrelationId
app.UseExceptionHandler();                       // 3. 例外 → 統一錯誤格式
app.UseStatusCodePages();                        // 4. 無 body 的 404／405 補上統一格式
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();
app.UseMiddleware<SecurityHeadersMiddleware>();  // 5. 安全標頭
app.UseCors(CorsSetup.PolicyName);               // 6. 在驗證、限流之前；預檢請求在此結束

if (app.Environment.IsDevelopment())
{
    // Swagger UI 是靜態頁面（不是端點），放在驗證之前，否則會被「預設全部需登入」擋下
    app.UseSwaggerUI(o =>
    {
        o.SwaggerEndpoint("/openapi/v1.json", "ShoppingMall API v1");
        o.RoutePrefix = "swagger";
    });
}

app.UseAuthentication();                         // 7.
                                                 // 8. UseRateLimiter
app.UseAuthorization();                          // 9.

if (app.Environment.IsDevelopment())
    app.MapOpenApi().AllowAnonymous();           // /openapi/v1.json；FallbackPolicy 下需明確允許匿名

app.MapControllers();

app.Run();
