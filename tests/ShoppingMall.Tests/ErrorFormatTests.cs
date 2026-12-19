using System.Net;
using System.Text;
using ShoppingMall.Tests.Infrastructure;

namespace ShoppingMall.Tests;

/// <summary>所有錯誤皆為統一格式。</summary>
public sealed class ErrorFormatTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // 預設全部需登入：沒帶 Token 時，404／405／415 都會先被回成 401（另有測試驗證），所以這裡用已登入的 client
    private readonly HttpClient _client = factory.CreateAuthenticatedClient();
    private const string Echo = "/api/__test/echo";
    private const string ValidBody = """{"items":[{"productId":"IP16P-256-BLK","quantity":2}],"name":"王小明","remark":""}""";

    [Fact]
    public async Task UnknownRoute_Returns404_NotFound()
    {
        var res = await _client.GetAsync("/api/does-not-exist");
        var problem = await ProblemAssert.IsProblem(res, 404, "NOT_FOUND");
        Assert.Empty(problem.Errors);
    }

    [Fact]
    public async Task UnknownRoute_WithHtmlAccept_StillReturnsProblemJson()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/does-not-exist");
        req.Headers.Accept.ParseAdd("text/html");
        await ProblemAssert.IsProblem(await _client.SendAsync(req), 404, "NOT_FOUND");
    }

    [Fact]
    public async Task WrongMethod_Returns405_MethodNotAllowed()
    {
        var res = await _client.PostJsonText("/api/__test/throw", "{}");
        await ProblemAssert.IsProblem(res, 405, "METHOD_NOT_ALLOWED");
    }

    [Fact]
    public async Task UnhandledException_Returns500_WithoutInternalDetails_AndKeepsHeaders()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/__test/throw");
        req.Headers.Add("Origin", "http://localhost:4200");
        var res = await _client.SendAsync(req);

        await ProblemAssert.IsProblem(res, 500, "INTERNAL_ERROR");
        var body = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("internal secret", body);
        Assert.DoesNotContain("InvalidOperationException", body);
        Assert.DoesNotContain("/Users/", body);

        // 例外處理會清除先前設定的標頭；以 OnStarting 寫入的標頭與 CORS 標頭仍要存在
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("http://localhost:4200", res.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task BusinessException_Returns422_WithAllErrors()
    {
        var res = await _client.GetAsync("/api/__test/business");
        var problem = await ProblemAssert.IsProblem(res, 422, "ORDER_VALIDATION_FAILED");
        Assert.Equal(["items[1].quantity", "recipient.phone"], problem.Errors.Select(e => e.Field));
        Assert.Equal(["OUT_OF_STOCK", "INVALID_RECIPIENT"], problem.Errors.Select(e => e.Code));
    }

    [Theory]
    [InlineData("text/plain")]
    [InlineData("application/x-www-form-urlencoded")]
    public async Task NonJsonContentType_Returns415(string contentType)
    {
        var res = await _client.PostAsync(Echo, new StringContent(ValidBody, Encoding.UTF8, contentType));
        await ProblemAssert.IsProblem(res, 415, "UNSUPPORTED_MEDIA_TYPE");
    }

    [Fact]
    public async Task ValidBody_WithEmptyStrings_IsAccepted()
    {
        // "remark": "" 是合法輸入；姓名空白要交給業務檢核（422），不能在格式層被擋成 400
        var res = await _client.PostJsonText(Echo, """{"items":[],"name":"","remark":""}""");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Theory]
    [InlineData("""{"items":[{"productId":"A","quantity":"2"}],"name":"x"}""", "items[0].quantity")]   // 字串數字
    [InlineData("""{"items":[{"productId":"A","quantity":1.5}],"name":"x"}""", "items[0].quantity")]   // 小數
    [InlineData("""{"items":[{"productId":"A","quantity":1,"quantity":99}],"name":"x"}""", null)]      // 重複欄位
    [InlineData("""{"items":[{"productId":"A","quantity":1}],"name":"x","price":1}""", null)]           // 未知欄位
    [InlineData("""{"items":[{"productId":"A","quantity":1}""", null)]                                  // JSON 不完整
    public async Task MalformedJson_Returns400_WithNormalizedFields(string json, string? expectedField)
    {
        var res = await _client.PostJsonText(Echo, json);
        var problem = await ProblemAssert.IsProblem(res, 400, "VALIDATION_FAILED");

        Assert.NotEmpty(problem.Errors);
        Assert.All(problem.Errors, e =>
        {
            Assert.Equal("VALIDATION_FAILED", e.Code);
            Assert.Equal("格式不正確", e.Message);
            if (e.Field is null) return;
            Assert.False(e.Field.StartsWith('$'), $"欄位不應含 $ 前綴：{e.Field}");
            Assert.True(char.IsLower(e.Field[0]), $"欄位應為 camelCase：{e.Field}");
            Assert.NotEqual("request", e.Field);
        });
        if (expectedField is not null)
            Assert.Contains(problem.Errors, e => e.Field == expectedField);
    }

    [Fact]
    public async Task MissingRequiredItems_And_LongRemark_Return400_WithCamelCaseFields()
    {
        var json = $$"""{"name":"x","remark":"{{new string('a', 201)}}"}""";
        var problem = await ProblemAssert.IsProblem(await _client.PostJsonText(Echo, json), 400, "VALIDATION_FAILED");
        Assert.Equal(["items", "remark"], problem.Errors.Select(e => e.Field).Order());
    }

    [Fact]
    public async Task ErrorMessages_DoNotEchoUserInput()
    {
        var res = await _client.PostJsonText(Echo, """{"items":[{"productId":"A","quantity":"<script>x</script>"}],"name":"x"}""");
        var body = await res.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.DoesNotContain("script", body);
    }
}

/// <summary>超過 10 KB 回 413。Kestrel 的限制只在真正的 Kestrel 上生效。</summary>
public sealed class PayloadLimitTests(KestrelApiFactory factory) : IClassFixture<KestrelApiFactory>
{
    [Fact]
    public async Task BodyOver10KB_Returns413()
    {
        factory.StartServer();
        var client = factory.CreateClient();
        var json = $$"""{"items":[],"name":"x","remark":"{{new string('a', 11 * 1024)}}"}""";

        var res = await client.PostJsonText("/api/__test/echo", json);
        await ProblemAssert.IsProblem(res, 413, "PAYLOAD_TOO_LARGE");
    }
}
