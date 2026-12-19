using System.Net.Http.Json;
using System.Text.Json;

namespace ShoppingMall.Tests.Infrastructure;

/// <summary>統一錯誤格式的測試用模型與斷言。</summary>
public sealed record Problem(int Status, string Code, string Title, string? Detail, string TraceId, List<ProblemError> Errors);

public sealed record ProblemError(string? Field, string Code, string Message);

public static class ProblemAssert
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>斷言狀態碼、Content-Type、錯誤碼，以及 traceId 等於 X-Correlation-Id。</summary>
    public static async Task<Problem> IsProblem(HttpResponseMessage response, int status, string code)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True((int)response.StatusCode == status, $"預期 {status}，實際 {(int)response.StatusCode}：{raw}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var problem = JsonSerializer.Deserialize<Problem>(raw, Json);
        Assert.NotNull(problem);
        Assert.Equal(status, problem.Status);
        Assert.Equal(code, problem.Code);
        Assert.False(string.IsNullOrWhiteSpace(problem.Title));
        Assert.NotNull(problem.Errors);

        Assert.True(response.Headers.TryGetValues("X-Correlation-Id", out var ids), "缺少 X-Correlation-Id 標頭");
        Assert.Equal(ids.Single(), problem.TraceId);

        using var doc = JsonDocument.Parse(raw);
        Assert.False(doc.RootElement.TryGetProperty("type", out _), "不應輸出 type");
        return problem;
    }

    public static Task<HttpResponseMessage> PostJsonText(this HttpClient client, string url, string json) =>
        client.PostAsync(url, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

    public static Task<HttpResponseMessage> PostJsonObject<T>(this HttpClient client, string url, T body) =>
        client.PostAsJsonAsync(url, body);
}
