using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Namotion.Devices.Wallbox.Model;

namespace Namotion.Devices.Wallbox;

public class WallboxClient
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string _email;
    private readonly string _password;

    // A command can be sent while the sessions are read. So the sign-in is immutable, a request uses the one it checked, and a failure
    // drops only that one with CompareExchange, never a newer one that another request got meanwhile.
    private volatile SignIn? _signIn;

    // Held while checking and renewing the sign-in, so that concurrent requests share one sign-in. Never held during a request.
    private readonly SemaphoreSlim _signInLock = new(1, 1);

    /// <summary>
    /// How long a request can take. A command waits for a running status read, so a cloud that does not answer must not hold it back for long.
    /// </summary>
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);

    private const string BaseUrl = "https://api.wall-box.com/";
    private const string AuthUrl = "https://user-api.wall-box.com/users/signin";
    private const string RefreshUrl = "https://user-api.wall-box.com/users/refresh-token";

    public WallboxClient(IHttpClientFactory httpClientFactory, string email, string password)
    {
        _httpClientFactory = httpClientFactory;
        _email = email;
        _password = password;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var httpClient = _httpClientFactory.CreateClient();
        httpClient.Timeout = RequestTimeout;
        return await httpClient.SendAsync(request, cancellationToken);
    }

    public async Task<ChargerInformation[]> GetChargersAsync(CancellationToken cancellationToken)
    {
        return await AuthenticateAsync(async accessToken =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}v3/chargers/groups");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            var response = await SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            var jsonDocument = JsonDocument.Parse(responseBody);

            var chargers = new List<ChargerInformation>();
            foreach (var group in jsonDocument.RootElement.GetProperty("result").GetProperty("groups").EnumerateArray())
            {
                foreach (var charger in group.GetProperty("chargers").EnumerateArray())
                {
                    chargers.Add(new ChargerInformation
                    {
                        Id = charger.TryGetProperty("id", out var id) ? id.ToString() : null,
                        Name = charger.TryGetProperty("name", out var name) ? name.GetString() : null,
                        SerialNumber = charger.TryGetProperty("serialNumber", out var sn)
                            ? sn.GetString()
                            : charger.TryGetProperty("id", out var idFallback) ? idFallback.ToString() : null,
                    });
                }
            }

            return chargers.ToArray();
        }, cancellationToken);
    }

    internal async Task<ChargerStatusResponse> GetChargerStatusAsync(string chargerId, CancellationToken cancellationToken)
    {
        return await AuthenticateAsync(async accessToken =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}chargers/status/{chargerId}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            var response = await SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<ChargerStatusResponse>(responseBody) ?? new ChargerStatusResponse();
        }, cancellationToken);
    }

    internal async Task<ChargingSessionData[]> GetChargingSessionsAsync(
        int groupId, int chargerId, DateTimeOffset startTime, DateTimeOffset endTime,
        CancellationToken cancellationToken)
    {
        return await AuthenticateAsync(async accessToken =>
        {
            var filters = $"{{\"filters\":[" +
                $"{{\"field\":\"start_time\",\"operator\":\"gte\",\"value\":{startTime.ToUnixTimeSeconds()}}}," +
                $"{{\"field\":\"start_time\",\"operator\":\"lt\",\"value\":{endTime.ToUnixTimeSeconds()}}}," +
                $"{{\"field\":\"charger_id\",\"operator\":\"eq\",\"value\":{chargerId}}}]}}";

            var url = $"{BaseUrl}v4/groups/{groupId}/charger-charging-sessions" +
                $"?filters={Uri.EscapeDataString(filters)}&fields[charger_charging_session]=&limit=10000&offset=0";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            var response = await SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            return JsonSerializer.Deserialize<ChargingSessionsResponse>(responseBody)?.Data ?? [];
        }, cancellationToken);
    }

    internal async Task SetMaximumChargingCurrentAsync(string chargerId, int current, CancellationToken cancellationToken)
    {
        await ControlChargerAsync(chargerId, "maxChargingCurrent", current, cancellationToken);
    }

    internal async Task LockAsync(string chargerId, CancellationToken cancellationToken)
    {
        await ControlChargerAsync(chargerId, "locked", 1, cancellationToken);
    }

    internal async Task UnlockAsync(string chargerId, CancellationToken cancellationToken)
    {
        await ControlChargerAsync(chargerId, "locked", 0, cancellationToken);
    }

    internal async Task ResumeAsync(string chargerId, CancellationToken cancellationToken)
    {
        await PerformRemoteActionAsync(chargerId, 1, cancellationToken);
    }

    internal async Task PauseAsync(string chargerId, CancellationToken cancellationToken)
    {
        await PerformRemoteActionAsync(chargerId, 2, cancellationToken);
    }

    internal async Task RebootAsync(string chargerId, CancellationToken cancellationToken)
    {
        await PerformRemoteActionAsync(chargerId, 3, cancellationToken);
    }

    internal async Task UpdateFirmwareAsync(string chargerId, CancellationToken cancellationToken)
    {
        await PerformRemoteActionAsync(chargerId, 5, cancellationToken);
    }

    internal async Task SetEnergyPriceAsync(string chargerId, decimal price, CancellationToken cancellationToken)
    {
        await ControlChargerConfigAsync(chargerId, new Dictionary<string, object> { ["energy_price"] = price }, cancellationToken);
    }

    internal async Task SetIcpMaxCurrentAsync(string chargerId, int current, CancellationToken cancellationToken)
    {
        await ControlChargerConfigAsync(chargerId, new Dictionary<string, object> { ["icp_max_current"] = current }, cancellationToken);
    }

    internal async Task SetEcoSmartAsync(string chargerId, WallboxEcoSmartMode mode, CancellationToken cancellationToken)
    {
        await AuthenticateAsync<object?>(async accessToken =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, $"{BaseUrl}v4/chargers/{chargerId}/eco-smart");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            var data = new
            {
                data = new
                {
                    attributes = new
                    {
                        percentage = 100,
                        enabled = mode != WallboxEcoSmartMode.Disabled ? 1 : 0,
                        mode = (int)mode
                    },
                    type = "eco_smart"
                }
            };
            request.Content = new StringContent(JsonSerializer.Serialize(data), Encoding.UTF8, "application/json");

            var response = await SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            return null;
        }, cancellationToken);
    }

    private async Task ControlChargerAsync(string chargerId, string key, object value, CancellationToken cancellationToken)
    {
        await AuthenticateAsync<object?>(async accessToken =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, $"{BaseUrl}v2/charger/{chargerId}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Content = new StringContent(
                JsonSerializer.Serialize(new Dictionary<string, object> { [key] = value }),
                Encoding.UTF8, "application/json");

            var response = await SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            return null;
        }, cancellationToken);
    }

    private async Task ControlChargerConfigAsync(string chargerId, Dictionary<string, object> data, CancellationToken cancellationToken)
    {
        await AuthenticateAsync<object?>(async accessToken =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}chargers/config/{chargerId}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Content = new StringContent(JsonSerializer.Serialize(data), Encoding.UTF8, "application/json");

            var response = await SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            return null;
        }, cancellationToken);
    }

    // Remote action codes for POST /v3/chargers/{id}/remote-action.
    // 1 = Resume, 2 = Pause, 3 = Reboot, 4 = Factory Reset, 5 = Update Firmware, 9 = Resume Schedule/EcoSmart
    // See https://github.com/SKB-CGN/wallbox#variables-for-action-value
    // See https://github.com/home-assistant/core/blob/dev/homeassistant/components/wallbox/coordinator.py
    private async Task PerformRemoteActionAsync(string chargerId, int action, CancellationToken cancellationToken)
    {
        await AuthenticateAsync<object?>(async accessToken =>
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{BaseUrl}v3/chargers/{chargerId}/remote-action");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Content = new StringContent(
                JsonSerializer.Serialize(new Dictionary<string, object> { ["action"] = action }),
                Encoding.UTF8, "application/json");

            var response = await SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            return null;
        }, cancellationToken);
    }

    private async Task<T> AuthenticateAsync<T>(Func<string, Task<T>> action, CancellationToken cancellationToken)
    {
        var signIn = await EnsureAuthenticatedAsync(cancellationToken);

        try
        {
            return await action(signIn.AccessToken);
        }
        catch (HttpRequestException exception) when (exception.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            // The tokens may have been revoked server-side: sign in again with the password and retry once.
            Interlocked.CompareExchange(ref _signIn, null, signIn);

            var renewed = await EnsureAuthenticatedAsync(cancellationToken);
            return await action(renewed.AccessToken);
        }
        catch (HttpRequestException)
        {
            // Renews the access token at the next request, with the refresh token when it is still valid.
            Interlocked.CompareExchange(ref _signIn, signIn with { ExpiresAt = DateTimeOffset.MinValue }, signIn);
            throw;
        }
    }

    private async Task<SignIn> EnsureAuthenticatedAsync(CancellationToken cancellationToken)
    {
        if (_signIn is { IsValid: true } current)
            return current;

        await _signInLock.WaitAsync(cancellationToken);
        try
        {
            // Another request can have signed in while this one waited.
            var last = _signIn;
            if (last is { IsValid: true })
                return last;

            // Try refresh token first (avoids sending credentials)
            if (last is { CanRefresh: true })
            {
                using var refreshRequest = new HttpRequestMessage(HttpMethod.Get, RefreshUrl);
                refreshRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", last.RefreshToken);
                refreshRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                refreshRequest.Headers.Add("Partner", "wallbox");

                var refreshResponse = await SendAsync(refreshRequest, cancellationToken);
                if (refreshResponse.IsSuccessStatusCode)
                {
                    return _signIn = ParseSignIn(await refreshResponse.Content.ReadAsStringAsync(cancellationToken), last);
                }

                // Refresh failed — fall through to full signin
            }

            // Full signin with credentials
            var authHeaderValue = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_email}:{_password}"));

            using var request = new HttpRequestMessage(HttpMethod.Get, AuthUrl);
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", authHeaderValue);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Add("Partner", "wallbox");

            var response = await SendAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();

            return _signIn = ParseSignIn(await response.Content.ReadAsStringAsync(cancellationToken), last);
        }
        finally
        {
            _signInLock.Release();
        }
    }

    // Keeps the refresh token of the last sign-in when the answer has none.
    private static SignIn ParseSignIn(string responseBody, SignIn? last)
    {
        try
        {
            using var jsonDocument = JsonDocument.Parse(responseBody);
            var attributes = jsonDocument.RootElement.GetProperty("data").GetProperty("attributes");

            // Wallbox API returns TTL as an absolute Unix timestamp in milliseconds
            return new SignIn(
                attributes.GetProperty("token").GetString() ?? throw new InvalidOperationException("The token is null."),
                DateTimeOffset.FromUnixTimeMilliseconds(attributes.GetProperty("ttl").GetInt64()),
                attributes.TryGetProperty("refresh_token", out var refreshToken) ? refreshToken.GetString() : last?.RefreshToken,
                attributes.TryGetProperty("refresh_token_ttl", out var refreshTtl)
                    ? DateTimeOffset.FromUnixTimeMilliseconds(refreshTtl.GetInt64())
                    : last?.RefreshTokenExpiresAt ?? DateTimeOffset.MinValue);
        }
        catch (Exception exception) // Only parsing runs here, so any failure means an unexpected body.
        {
            throw new InvalidOperationException("The Wallbox cloud answered the sign-in with an unexpected body.", exception);
        }
    }

    private sealed record SignIn(string AccessToken, DateTimeOffset ExpiresAt, string? RefreshToken, DateTimeOffset RefreshTokenExpiresAt)
    {
        public bool IsValid => ExpiresAt > DateTimeOffset.UtcNow;

        public bool CanRefresh => RefreshToken is not null && RefreshTokenExpiresAt > DateTimeOffset.UtcNow;
    }
}
