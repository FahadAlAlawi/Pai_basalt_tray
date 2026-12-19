using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PaiBasaltTray;

public sealed class ApiResult
{
    public bool Ok { get; init; }
    public int Status { get; init; }
    public string? Error { get; init; }
    public JsonNode? Json { get; init; }

    public static ApiResult Fail(string error, int status = 0) => new() { Ok = false, Error = error, Status = status };
}

/// <summary>HTTP-клиент управляющего API Basalt (127.0.0.1:port + API-ключ).</summary>
public sealed class BasaltApi
{
    public readonly record struct Target(string BaseUrl, string? Key);

    private readonly HttpClient _http;

    public BasaltApi()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(3),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AllowAutoRedirect = true,
        };
        _http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private static HttpRequestMessage Request(Target t, HttpMethod method, string path, object? body = null)
    {
        var req = new HttpRequestMessage(method, t.BaseUrl.TrimEnd('/') + path);
        if (!string.IsNullOrEmpty(t.Key))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", t.Key);
        if (body != null)
        {
            var json = JsonSerializer.Serialize(body);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }
        return req;
    }

    /// <summary>Тихий GET: null при любой ошибке (используется для опроса).</summary>
    public async Task<JsonNode?> GetAsync(Target t, string path, int timeoutMs = 1500, CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            using var req = Request(t, HttpMethod.Get, path);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            var text = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text)) return null;
            return JsonNode.Parse(text);
        }
        catch
        {
            return null;
        }
    }

    public async Task<ApiResult> PostAsync(Target t, string path, object? body = null, int timeoutMs = 3600_000, CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            using var req = Request(t, HttpMethod.Post, path, body ?? new { });
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false);
            var text = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            JsonNode? json = null;
            if (!string.IsNullOrWhiteSpace(text))
            {
                try { json = JsonNode.Parse(text); } catch { /* не JSON */ }
            }
            if (resp.IsSuccessStatusCode)
                return new ApiResult { Ok = true, Status = (int)resp.StatusCode, Json = json };

            var msg = ExtractError(json) ?? $"HTTP {(int)resp.StatusCode}";
            return new ApiResult { Ok = false, Status = (int)resp.StatusCode, Error = msg, Json = json };
        }
        catch (OperationCanceledException)
        {
            return ApiResult.Fail(L.T("api.timeout"));
        }
        catch (Exception ex)
        {
            return ApiResult.Fail(ex.Message);
        }
    }

    private static string? ExtractError(JsonNode? json)
    {
        if (json is not JsonObject o) return null;
        if (o["error"] is JsonObject err) return J.S(err["message"]) ?? J.S(err["type"]);
        if (o["error"] is JsonValue) return J.S(o["error"]);
        return J.S(o["message"]);
    }
}
