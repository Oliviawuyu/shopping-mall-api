using System.Net;
using ShoppingMall.Tests.Infrastructure;

namespace ShoppingMall.Tests;

/// <summary>CorrelationId、安全標頭、CORS。</summary>
public sealed class PipelineTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // 預設全部需登入：沒帶 Token 時，404／405／415 都會先被回成 401（另有測試驗證），所以這裡用已登入的 client
    private readonly HttpClient _client = factory.CreateAuthenticatedClient();
    private const string Allowed = "http://localhost:4200";
    private const string Evil = "https://evil.example";

    [Fact]
    public async Task CorrelationId_ValidIncoming_IsEchoed()
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/x");
        req.Headers.Add("X-Correlation-Id", "abc-12345678");
        var res = await _client.SendAsync(req);

        Assert.Equal("abc-12345678", res.Headers.GetValues("X-Correlation-Id").Single());
        var problem = await ProblemAssert.IsProblem(res, 404, "NOT_FOUND");
        Assert.Equal("abc-12345678", problem.TraceId);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("has space 123456")]
    [InlineData("{\"EventType\":\"ORDER_CREATED\"}")]
    public async Task CorrelationId_InvalidIncoming_IsReplaced(string incoming)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/x");
        req.Headers.TryAddWithoutValidation("X-Correlation-Id", incoming);
        var res = await _client.SendAsync(req);

        var id = res.Headers.GetValues("X-Correlation-Id").Single();
        Assert.NotEqual(incoming, id);
        Assert.Matches("^[0-9a-f]{32}$", id);
    }

    [Fact]
    public async Task SecurityHeaders_ArePresent()
    {
        var res = await _client.GetAsync("/api/x");
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", res.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", res.Headers.GetValues("Referrer-Policy").Single());
        Assert.True(res.Headers.CacheControl?.NoStore);
        Assert.Equal("default-src 'none'; frame-ancestors 'none'",
            res.Headers.GetValues("Content-Security-Policy").Single());
        Assert.False(res.Headers.Contains("Server"));
    }

    [Fact]
    public async Task Preflight_FromAllowedOrigin_EchoesExactOrigin()
    {
        var res = await _client.SendAsync(Preflight(Allowed));

        Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        Assert.Equal(Allowed, res.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("600", res.Headers.GetValues("Access-Control-Max-Age").Single());
        Assert.False(res.Headers.Contains("Access-Control-Allow-Credentials"));
        var allowedHeaders = string.Join(",", res.Headers.GetValues("Access-Control-Allow-Headers")).ToLowerInvariant();
        Assert.Contains("idempotency-key", allowedHeaders);
    }

    [Fact]
    public async Task Preflight_FromUnknownOrigin_HasNoAllowOrigin()
    {
        var res = await _client.SendAsync(Preflight(Evil));
        Assert.False(res.Headers.Contains("Access-Control-Allow-Origin"));
    }

    private static HttpRequestMessage Preflight(string origin)
    {
        var req = new HttpRequestMessage(HttpMethod.Options, "/api/__test/echo");
        req.Headers.Add("Origin", origin);
        req.Headers.Add("Access-Control-Request-Method", "POST");
        req.Headers.Add("Access-Control-Request-Headers", "content-type,idempotency-key");
        return req;
    }
}
