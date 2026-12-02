using System.Buffers;
using System.ComponentModel;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices;
using HomeBlaze.Abstractions.Networking;
using HomeBlaze.Abstractions.Sensors;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Devices.MyStrom.Model;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace Namotion.Devices.MyStrom;

[Category("Switches")]
[Description("myStrom WiFi Switch with power metering, temperature sensing, and relay control")]
[DisplayName("myStrom switch")]
[SubjectIcon("Power")]
[InterceptorSubject]
public partial class MyStromSwitch : BackgroundService,
    IConfigurable,
    IMonitoredService,
    ITitleProvider,
    IIconProvider,
    ILastUpdatedProvider,
    IConnectionState,
    IPowerRelay,
    IPowerMeter,
    ITemperatureSensor,
    INetworkAdapter,
    INetworkHost,
    IUptimeState
{
    // Bounds the polling reads only, because operations may be blocking calls that legitimately take longer.
    // Without it a switch that accepts the connection but never answers holds the last values for the 100 seconds of the HttpClient default.
    internal TimeSpan PollRequestTimeout { get; init; } = TimeSpan.FromSeconds(10);

    // They can add a user name, path, query or fragment to a URL.
    private static readonly SearchValues<char> InvalidHostAddressCharacters = SearchValues.Create("/\\?#@");

    private readonly Func<HttpClient> _createHttpClient;
    private readonly ILogger<MyStromSwitch> _logger;
    private readonly SemaphoreSlim _configChangedSignal = new(0, 1);


    [Configuration]
    public partial string Name { get; set; }

    [Configuration]
    public partial string? HostAddress { get; set; }

    /// <summary>The API token set in the web interface of the switch, or <c>null</c> when the switch has none.</summary>
    [Configuration(IsSecret = true)]
    public partial string? ApiToken { get; set; }

    [Configuration]
    public partial bool AllowTurnOff { get; set; }

    [Configuration]
    public partial TimeSpan PollingInterval { get; set; }

    [Configuration]
    public partial TimeSpan RetryInterval { get; set; }

    [State(IsDiscrete = true)]
    public partial bool IsConnected { get; internal set; }

    [State(IsDiscrete = true)]
    public partial ServiceStatus Status { get; internal set; }

    // Tracked, so that the derived properties that read it change when it is fetched or reset.
    internal partial MyStromSwitchInformation? Information { get; set; }

    [State]
    public partial string? StatusMessage { get; internal set; }

    [State(Position = 950)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    [State(IsDiscrete = true)]
    public partial bool? IsOn { get; internal set; }

    [State(Unit = StateUnit.Watt)]
    public partial decimal? MeasuredPower { get; internal set; }

    [State(Unit = StateUnit.WattHour, IsCumulative = true)]
    public partial decimal? TotalImportedEnergy { get; internal set; }

    [Derived]
    public decimal? TotalExportedEnergy => null;

    [State(Unit = StateUnit.DegreeCelsius)]
    public partial decimal? Temperature { get; internal set; }

    [Category("Device")]
    public partial TimeSpan? Uptime { get; internal set; }

    [Derived]
    public string? Title => string.IsNullOrEmpty(Name) ? HostAddress : Name;

    [Derived]
    public string IconName => "Power";

    [Derived]
    public string? IconColor => IsOn switch
    {
        true => "Success",
        false => "Error",
        _ => null
    };

    [Derived]
    [State]
    public string? MacAddress => Information?.Mac;

    [Derived]
    [State]
    public string? IpAddress => Information?.Ip;

    [Derived]
    [State]
    public string? SubnetMask => Information?.Mask;

    [Derived]
    [State]
    public string? Gateway => Information?.Gateway;

    [Derived]
    [State(Position = 401)]
    [Category("Device")]
    public string? DeviceType => Information?.Type;

    [Derived]
    [State(Position = 402)]
    [Category("Device")]
    public string? FirmwareVersion => Information?.Version;

    public bool? IsWireless => true;
    public int? SignalStrength => null;

    [Derived]
    [PropertyAttribute("TurnOn", KnownAttributes.IsEnabled)]
    public bool TurnOn_IsEnabled => IsConnected && IsOn != true;

    [Derived]
    [PropertyAttribute("TurnOff", KnownAttributes.IsEnabled)]
    public bool TurnOff_IsEnabled => IsConnected && IsOn == true && AllowTurnOff;

    public MyStromSwitch(ILogger<MyStromSwitch> logger)
        : this(MyStromHttpClient.Create, logger)
    {
    }

    internal MyStromSwitch(Func<HttpClient> createHttpClient, ILogger<MyStromSwitch> logger)
    {
        _createHttpClient = createHttpClient;
        _logger = logger;

        Name = string.Empty;
        HostAddress = null;
        ApiToken = null;
        AllowTurnOff = true;
        PollingInterval = TimeSpan.FromSeconds(15);
        RetryInterval = TimeSpan.FromSeconds(30);

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;
        LastUpdated = null;
        IsOn = null;
        MeasuredPower = null;
        TotalImportedEnergy = null;
        Temperature = null;
        Uptime = null;
    }

    /// <summary>
    /// Gets the address of the web interface of a switch. It is always an http address, without a user name.
    /// </summary>
    /// <param name="hostAddress">The IP address or host name of the switch, optionally with a port, as in <see cref="HostAddress"/>.</param>
    /// <returns>The address, or <c>null</c> when <paramref name="hostAddress"/> is empty or anything else.</returns>
    public static Uri? GetWebInterfaceAddress(string? hostAddress)
    {
        var address = hostAddress?.Trim();
        if (string.IsNullOrEmpty(address) ||
            address.AsSpan().ContainsAny(InvalidHostAddressCharacters) ||
            address.Any(char.IsWhiteSpace))
        {
            return null;
        }

        // Text after the bracket of an IPv6 address is a path, also without a slash.
        return Uri.TryCreate($"http://{address}/", UriKind.Absolute, out var uri) && uri.AbsolutePath == "/" ? uri : null;
    }

    [Operation(Title = "Turn On", Icon = "PowerSettingsNew", Position = 1)]
    public async Task TurnOnAsync(CancellationToken cancellationToken)
    {
        using var client = _createHttpClient();
        (await GetAsync(client, "/relay?state=1", cancellationToken)).Dispose();
        await RefreshReportAsync(client, cancellationToken);
    }

    [Operation(Title = "Turn Off", Icon = "PowerOff", Position = 2)]
    public async Task TurnOffAsync(CancellationToken cancellationToken)
    {
        if (!AllowTurnOff)
            return;

        using var client = _createHttpClient();
        (await GetAsync(client, "/relay?state=0", cancellationToken)).Dispose();
        await RefreshReportAsync(client, cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (string.IsNullOrEmpty(HostAddress))
            {
                Status = ServiceStatus.Stopped;
                StatusMessage = "No IP address configured";
                try
                {
                    await _configChangedSignal.WaitAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                continue;
            }

            try
            {
                Status = ServiceStatus.Starting;
                StatusMessage = "Connecting...";

                using var client = _createHttpClient();
                using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken))
                {
                    connectTimeout.CancelAfter(PollRequestTimeout);
                    await FetchInformationAsync(client, connectTimeout.Token);
                    await EnsureApiTokenIsRequiredAsync(client, connectTimeout.Token);
                }

                Status = ServiceStatus.Running;
                StatusMessage = null;
                IsConnected = true;

                await RunPollingLoopAsync(client, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "MyStrom switch {HostAddress} connection failed", HostAddress);
                IsConnected = false;
                Status = ServiceStatus.Error;
                StatusMessage = GetFailureMessage(exception);
                IsOn = null;
                MeasuredPower = null;
                Temperature = null;

                // A changed configuration, such as a corrected API token, is tried at once.
                if (await _configChangedSignal.WaitAsync(RetryInterval, stoppingToken))
                {
                    Information = null;
                }
            }
        }

        Status = ServiceStatus.Stopped;
        StatusMessage = null;
    }

    // The poll timeout and the connect timeout of the handler both surface as an OperationCanceledException; both are 10 seconds.
    private string GetFailureMessage(Exception exception) => exception switch
    {
        OperationCanceledException => $"The device did not answer within {PollRequestTimeout.TotalSeconds:0.#} seconds.",
        JsonException => "The switch sent an unexpected answer. Check the IP address and the API token.",
        _ => exception.Message
    };

    private async Task RunPollingLoopAsync(HttpClient client, CancellationToken stoppingToken)
    {
        // Local to this loop, so that reports read by the turn on and off operations do not move the baseline.
        long? previousTimeSinceBoot = null;
        var hasPolled = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // One source per poll cycle; its expiry is not the stop token, so it lands in the poll failure path below.
                using var pollTimeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                pollTimeout.CancelAfter(PollRequestTimeout);
                var pollToken = pollTimeout.Token;

                var report = await RefreshReportAsync(client, pollToken);

                // The device restarted, for example after a firmware update, so its information may have changed.
                if (report.TimeSinceBoot < previousTimeSinceBoot)
                {
                    await FetchInformationAsync(client, pollToken);
                }

                previousTimeSinceBoot = report.TimeSinceBoot;

                await RefreshTemperatureAsync(client, pollToken);
                LastUpdated = DateTimeOffset.UtcNow;
                hasPolled = true;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            // Reconnects at once only after a successful poll on this connection. Otherwise the failure reaches the outer
            // catch, which waits: reconnecting at once would loop without a pause when only /info answers.
            catch (Exception exception) when (hasPolled)
            {
                _logger.LogWarning(exception, "MyStrom switch {HostAddress} poll failed", HostAddress);
                IsConnected = false;
                Status = ServiceStatus.Error;
                StatusMessage = GetFailureMessage(exception);
                return; // Exit polling loop to trigger reconnect
            }

            try
            {
                var signaled = await _configChangedSignal.WaitAsync(PollingInterval, stoppingToken);
                if (signaled)
                {
                    Information = null;
                    return; // Exit polling loop to reinitialize
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>
    /// When an API token is set, reads /report without it and fails when the switch answers with a report.
    /// </summary>
    /// <exception cref="InvalidOperationException">An API token is set, but the switch does not require one.</exception>
    private async Task EnsureApiTokenIsRequiredAsync(HttpClient client, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(ApiToken))
        {
            return;
        }

        // How a switch rejects a missing token is not documented, so only a readable report counts as not required.
        try
        {
            using var response = await GetAsync(client, "/report", cancellationToken, sendsApiToken: false);
            if (await response.Content.ReadFromJsonAsync<MyStromSwitchReport>(cancellationToken) is null)
            {
                return;
            }
        }
        catch (Exception exception) when (exception is HttpRequestException { StatusCode: not null } or JsonException)
        {
            return;
        }

        throw new InvalidOperationException(
            "An API token is set, but the switch does not require one. Set it on the switch, or remove it here.");
    }

    /// <summary>
    /// Sends a request to the switch, with the API token when one is set, unless <paramref name="sendsApiToken"/> is false.
    /// </summary>
    /// <exception cref="HttpRequestException">The request failed or the switch did not answer it with success.</exception>
    private async Task<HttpResponseMessage> GetAsync(
        HttpClient client, string pathAndQuery, CancellationToken cancellationToken, bool sendsApiToken = true)
    {
        // Never log the request: its text contains the token.
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://{HostAddress}{pathAndQuery}");

        // Read after the host address: the settings remove the token before they change the host address, so that the
        // token of the previous host is never sent to the new one.
        var apiToken = sendsApiToken ? ApiToken?.Trim() : null;
        var hasApiToken = !string.IsNullOrEmpty(apiToken);
        if (hasApiToken)
        {
            request.Headers.Add("Token", apiToken);
        }

        var response = await client.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw CreateRejectedException(response.StatusCode, hasApiToken);
        }
    }

    private static HttpRequestException CreateRejectedException(HttpStatusCode statusCode, bool hasApiToken)
    {
        var status = $"{(int)statusCode} {statusCode}";
        var message = (statusCode, hasApiToken) switch
        {
            (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, true) =>
                $"The switch denied access ({status}). Check that the API token matches the one set on the switch.",
            (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, false) =>
                $"The switch denied access ({status}). Enter the API token that is set on the switch.",
            _ => $"The switch rejected the request ({status})."
        };

        return new HttpRequestException(message, inner: null, statusCode);
    }

    private async Task FetchInformationAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await GetAsync(client, "/info", cancellationToken);

        Information = await response.Content.ReadFromJsonAsync<MyStromSwitchInformation>(cancellationToken);
    }

    private async Task<MyStromSwitchReport> RefreshReportAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await GetAsync(client, "/report", cancellationToken);

        var report = await response.Content.ReadFromJsonAsync<MyStromSwitchReport>(cancellationToken)
            ?? throw new JsonException("The report is empty.");

        IsOn = report.IsRelayOn;
        MeasuredPower = Math.Round(report.Power, 1);
        TotalImportedEnergy = Math.Round(report.EnergySinceBoot / 3600m, 2);
        Uptime = TimeSpan.FromSeconds(report.TimeSinceBoot);

        return report;
    }

    private async Task RefreshTemperatureAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await GetAsync(client, "/api/v1/temperature", cancellationToken);

        var temperature = await response.Content.ReadFromJsonAsync<MyStromSwitchTemperature>(cancellationToken);
        if (temperature != null)
        {
            Temperature = Math.Round(temperature.Compensated, 2);
        }
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default)
    {
        try { _configChangedSignal.Release(); }
        catch (SemaphoreFullException) { }

        return Task.CompletedTask;
    }
}
