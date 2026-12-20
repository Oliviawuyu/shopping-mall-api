using System.Net.Http.Json;
using System.Text.Json;

namespace ShoppingMall.Tests.Infrastructure;

/// <summary>統一回應格式的測試用模型與斷言。</summary>
public sealed record SuccessBody<T>(int Code, string Message, bool IsSuccess, T Data);

public sealed record ErrorBody(int Code, string Message, bool IsSuccess, string ErrorCode, List<ErrorItem> Errors, string TraceId);

public sealed record ErrorItem(string? Field, string Code, string Message);

public static class ResponseAssert
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>斷言為失敗格式：狀態碼、錯誤碼，以及 traceId 等於 X-Correlation-Id。</summary>
    public static async Task<ErrorBody> IsError(HttpResponseMessage response, int status, string errorCode)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True((int)response.StatusCode == status, $"預期 {status}，實際 {(int)response.StatusCode}：{raw}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        var body = JsonSerializer.Deserialize<ErrorBody>(raw, Json);
        Assert.NotNull(body);
        Assert.False(body.IsSuccess);
        Assert.Equal(status, body.Code);   // 內容的 code 與 HTTP 狀態碼一致
        Assert.Equal(errorCode, body.ErrorCode);
        Assert.False(string.IsNullOrWhiteSpace(body.Message));
        Assert.NotNull(body.Errors);

        Assert.True(response.Headers.TryGetValues("X-Correlation-Id", out var ids), "缺少 X-Correlation-Id 標頭");
        Assert.Equal(ids.Single(), body.TraceId);

        using var doc = JsonDocument.Parse(raw);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("data").ValueKind);
        return body;
    }

    /// <summary>斷言為成功格式，取出 data。</summary>
    public static async Task<T> ReadData<T>(this HttpResponseMessage response)
    {
        var raw = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"預期成功，實際 {(int)response.StatusCode}：{raw}");

        var body = JsonSerializer.Deserialize<SuccessBody<T>>(raw, Json);
        Assert.NotNull(body);
        Assert.True(body.IsSuccess);
        Assert.Equal((int)response.StatusCode, body.Code);
        Assert.NotNull(body.Data);
        Assert.DoesNotContain("\"errorCode\"", raw);   // 失敗才有的欄位不應出現
        return body.Data;
    }

    public static async Task<T> GetData<T>(this HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        return await response.ReadData<T>();
    }

    public static Task<HttpResponseMessage> PostJsonText(this HttpClient client, string url, string json)
    {
        return client.PostAsync(url, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
    }

    public static Task<HttpResponseMessage> PostJsonObject<T>(this HttpClient client, string url, T body)
    {
        return client.PostAsJsonAsync(url, body);
    }
}
