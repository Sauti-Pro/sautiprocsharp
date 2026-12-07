using System.Net.Http.Json;
using System.Text.Json;

namespace SautiPro;

/// <summary>The API said no, or could not be reached. <see cref="Code"/> is the API's status, e.g. insufficient_balance.</summary>
public class SautiProException : Exception
{
    public int HttpStatus { get; }
    public string? Code { get; }
    public JsonElement? Response { get; }
    /// <summary>Seconds to wait before trying again, when the API says.</summary>
    public int? RetryAfter { get; }

    public SautiProException(string message, int httpStatus = 0, string? code = null, JsonElement? response = null, Exception? inner = null)
        : base(message, inner)
    {
        HttpStatus = httpStatus;
        Code = code;
        Response = response;
        if (response is { ValueKind: JsonValueKind.Object } r && r.TryGetProperty("retry_after", out var ra) && ra.TryGetInt32(out var s))
            RetryAfter = s;
    }
}

/// <summary>
/// Sauti Pro API client.
/// <code>
/// var sp = new SautiProClient("SP-your-key");
/// await sp.SmsAsync("254712345678", "Your order has shipped", new { sender_id = "ACMEFOODS" });
/// </code>
/// </summary>
public class SautiProClient
{
    public const string Version = "1.0.0";
    private readonly HttpClient _http;

    /// <param name="apiKey">From Developers &gt; API keys.</param>
    /// <param name="baseUrl">Leave null for https://api.sautipro.co.ke, or your provider's address.</param>
    /// <param name="httpClient">Optional, e.g. from IHttpClientFactory.</param>
    public SautiProClient(string apiKey, string? baseUrl = null, HttpClient? httpClient = null)
    {
        if (string.IsNullOrWhiteSpace(apiKey)) throw new ArgumentException("An API key is required", nameof(apiKey));
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _http.BaseAddress = new Uri((baseUrl ?? "https://api.sautipro.co.ke").TrimEnd('/') + "/");
        _http.DefaultRequestHeaders.Add("X-API-Key", apiKey);
        _http.DefaultRequestHeaders.Add("Accept", "application/json");
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"sautipro-dotnet/{Version}");
    }

    // ---- SMS and WhatsApp ----

    /// <param name="options">sender_id, send_at (ISO date, up to 90 days ahead), dry_run</param>
    public Task<JsonElement> SmsAsync(string to, string message, object? options = null, CancellationToken ct = default)
        => PostAsync("api/sms/send", Merge(new() { ["to"] = to, ["message"] = message }, options), ct);

    /// <param name="options">send_at, dry_run. Messages are queued and paced to keep the number safe.</param>
    public Task<JsonElement> WhatsAppAsync(string sessionId, string to, string message, object? options = null, CancellationToken ct = default)
        => PostAsync("api/whatsapp/send", Merge(new() { ["session_id"] = sessionId, ["to"] = to, ["message"] = message }, options), ct);

    /// <param name="type">image, video, audio or document</param>
    public Task<JsonElement> WhatsAppMediaAsync(string sessionId, string to, string type, string url, object? options = null, CancellationToken ct = default)
        => PostAsync("api/whatsapp/send-media", Merge(new() { ["session_id"] = sessionId, ["to"] = to, ["type"] = type, ["url"] = url }, options), ct);

    /// <summary>WhatsApp first, SMS if WhatsApp can't. Options: sender_id, whatsapp_session_id.</summary>
    public Task<JsonElement> NotifyAsync(string to, string message, object? options = null, CancellationToken ct = default)
        => PostAsync("api/notifications/send", Merge(new() { ["to"] = to, ["message"] = message }, options), ct);

    // ---- One-time codes ----

    /// <param name="options">channel (auto|whatsapp|sms|voice), length, expiry_minutes, message, sender_id, session_id, reference</param>
    public Task<JsonElement> SendOtpAsync(string to, object? options = null, CancellationToken ct = default)
        => PostAsync("api/otp/send", Merge(new() { ["to"] = to }, options), ct);

    /// <summary>Pass the otp_id from SendOtpAsync, or the phone number. Throws for a wrong or expired code.</summary>
    public Task<JsonElement> VerifyOtpAsync(string otpIdOrPhone, string code, CancellationToken ct = default)
    {
        var key = otpIdOrPhone.StartsWith("OTP", StringComparison.OrdinalIgnoreCase) ? "otp_id" : "to";
        return PostAsync("api/otp/verify", new Dictionary<string, object?> { [key] = otpIdOrPhone, ["code"] = code }, ct);
    }

    /// <summary>true or false instead of throwing for a wrong, expired or used code.</summary>
    public async Task<bool> CheckOtpAsync(string otpIdOrPhone, string code, CancellationToken ct = default)
    {
        try
        {
            var r = await VerifyOtpAsync(otpIdOrPhone, code, ct);
            return r.TryGetProperty("verified", out var v) && v.ValueKind == JsonValueKind.True;
        }
        catch (SautiProException e) when (e.Code?.StartsWith("otp_") == true)
        {
            return false;
        }
    }

    // ---- Scheduled and account ----

    public Task<JsonElement> ScheduledAsync(IDictionary<string, string>? query = null, CancellationToken ct = default) => GetAsync("api/scheduled/list", query, ct);
    public Task<JsonElement> CancelScheduledAsync(string scheduledId, CancellationToken ct = default) => PostAsync("api/scheduled/cancel/" + Uri.EscapeDataString(scheduledId), null, ct);
    public Task<JsonElement> BalanceAsync(CancellationToken ct = default) => GetAsync("api/account/balance", null, ct);
    public Task<JsonElement> AccountAsync(CancellationToken ct = default) => GetAsync("api/account/details", null, ct);

    // ---- Anything else ----

    public Task<JsonElement> GetAsync(string path, IDictionary<string, string>? query = null, CancellationToken ct = default)
    {
        var qs = query is { Count: > 0 } ? "?" + string.Join("&", query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}")) : "";
        return SendAsync(new HttpRequestMessage(HttpMethod.Get, path.TrimStart('/') + qs), ct);
    }

    public Task<JsonElement> PostAsync(string path, object? body = null, CancellationToken ct = default)
        => SendAsync(new HttpRequestMessage(HttpMethod.Post, path.TrimStart('/')) { Content = JsonContent.Create(body ?? new Dictionary<string, object?>()) }, ct);

    private async Task<JsonElement> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        HttpResponseMessage res;
        try
        {
            res = await _http.SendAsync(req, ct);
        }
        catch (HttpRequestException e)
        {
            throw new SautiProException("Could not reach Sauti Pro: " + e.Message, inner: e);
        }

        var status = (int)res.StatusCode;
        JsonElement json;
        try
        {
            json = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct)).RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new SautiProException($"Unexpected response (HTTP {status})", status);
        }

        var failed = json.ValueKind == JsonValueKind.Object && json.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.False;
        if (status >= 400 || failed)
        {
            string? Str(string name) => json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            throw new SautiProException(Str("error") ?? Str("message") ?? $"Request failed (HTTP {status})", status, Str("status"), json);
        }
        return json;
    }

    private static Dictionary<string, object?> Merge(Dictionary<string, object?> body, object? options)
    {
        if (options == null) return body;
        var extra = JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(options)) ?? new();
        foreach (var (k, v) in extra) body[k] = v;
        return body;
    }
}
