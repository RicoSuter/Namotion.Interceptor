using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HomeBlaze.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.MyStrom.Model;

namespace Namotion.Devices.MyStrom;

/// <summary>Polls a myStrom switch over HTTP and runs its relay operations.</summary>
internal sealed class MyStromPoller : BackgroundService
{
    private readonly MyStromSwitch _device;
    private readonly Func<HttpClient> _createHttpClient;
    private readonly ILogger _logger;

    public MyStromPoller(MyStromSwitch device, Func<HttpClient> createHttpClient, ILogger<MyStromPoller>? logger)
    {
        _device = device;
        _createHttpClient = createHttpClient;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Switches the relay and reads the report that shows the new state.</summary>
    /// <exception cref="HttpRequestException">The switch did not answer the request with success.</exception>
    /// <exception cref="JsonException">The report after the switch is not a report.</exception>
    public async Task SetRelayAsync(bool isOn, CancellationToken cancellationToken)
    {
        using var client = _createHttpClient();
        (await GetAsync(client, isOn ? "/relay?state=1" : "/relay?state=0", cancellationToken)).Dispose();
        await RefreshReportAsync(client, cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _device.SetActiveService(this);
        try
        {
            await RunAsync(stoppingToken);
        }
        finally
        {
            _device.ClearActiveService(this);
        }
    }

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (string.IsNullOrEmpty(_device.HostAddress))
            {
                _device.Status = ServiceStatus.Stopped;
                _device.StatusMessage = "No IP address configured";
                try
                {
                    await _device.ConfigurationChanged.WaitAsync(stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                continue;
            }

            try
            {
                _device.Status = ServiceStatus.Starting;
                _device.StatusMessage = "Connecting...";

                using var client = _createHttpClient();
                using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken))
                {
                    connectTimeout.CancelAfter(_device.PollRequestTimeout);
                    await FetchInformationAsync(client, connectTimeout.Token);
                    await EnsureApiTokenIsRequiredAsync(client, connectTimeout.Token);
                }

                _device.Status = ServiceStatus.Running;
                _device.StatusMessage = null;
                _device.IsConnected = true;

                await RunPollingLoopAsync(client, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "MyStrom switch {HostAddress} connection failed", _device.HostAddress);
                _device.IsConnected = false;
                _device.Status = ServiceStatus.Error;
                _device.StatusMessage = GetFailureMessage(exception);
                _device.IsOn = null;
                _device.MeasuredPower = null;
                _device.Temperature = null;

                try
                {
                    // A changed configuration, such as a corrected API token, is tried at once.
                    if (await _device.ConfigurationChanged.WaitAsync(_device.RetryInterval, stoppingToken))
                    {
                        _device.Information = null;
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
            }
        }

        _device.IsConnected = false;
        _device.Status = ServiceStatus.Stopped;
        _device.StatusMessage = null;
    }

    // The poll timeout and the connect timeout of the handler both surface as an OperationCanceledException; both are 10 seconds.
    private string GetFailureMessage(Exception exception) => exception switch
    {
        OperationCanceledException => $"The device did not answer within {_device.PollRequestTimeout.TotalSeconds:0.#} seconds.",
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
                pollTimeout.CancelAfter(_device.PollRequestTimeout);
                var pollToken = pollTimeout.Token;

                var report = await RefreshReportAsync(client, pollToken);

                // The device restarted, for example after a firmware update, so its information may have changed.
                if (report.TimeSinceBoot < previousTimeSinceBoot)
                {
                    await FetchInformationAsync(client, pollToken);
                }

                previousTimeSinceBoot = report.TimeSinceBoot;

                await RefreshTemperatureAsync(client, pollToken);
                _device.LastUpdated = DateTimeOffset.UtcNow;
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
                _logger.LogWarning(exception, "MyStrom switch {HostAddress} poll failed", _device.HostAddress);
                _device.IsConnected = false;
                _device.Status = ServiceStatus.Error;
                _device.StatusMessage = GetFailureMessage(exception);
                return; // Exit polling loop to trigger reconnect
            }

            try
            {
                var signaled = await _device.ConfigurationChanged.WaitAsync(_device.PollingInterval, stoppingToken);
                if (signaled)
                {
                    _device.Information = null;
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
        if (string.IsNullOrWhiteSpace(_device.ApiToken))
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
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://{_device.HostAddress}{pathAndQuery}");

        // Read after the host address: the settings remove the token before they change the host address, so that the
        // token of the previous host is never sent to the new one.
        var apiToken = sendsApiToken ? _device.ApiToken?.Trim() : null;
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

        _device.Information = await response.Content.ReadFromJsonAsync<MyStromSwitchInformation>(cancellationToken);
    }

    private async Task<MyStromSwitchReport> RefreshReportAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await GetAsync(client, "/report", cancellationToken);

        var report = await response.Content.ReadFromJsonAsync<MyStromSwitchReport>(cancellationToken)
            ?? throw new JsonException("The report is empty.");

        _device.IsOn = report.IsRelayOn;
        _device.MeasuredPower = Math.Round(report.Power, 1);
        _device.TotalImportedEnergy = Math.Round(report.EnergySinceBoot / 3600m, 2);
        _device.Uptime = TimeSpan.FromSeconds(report.TimeSinceBoot);

        return report;
    }

    private async Task RefreshTemperatureAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await GetAsync(client, "/api/v1/temperature", cancellationToken);

        var temperature = await response.Content.ReadFromJsonAsync<MyStromSwitchTemperature>(cancellationToken);
        if (temperature != null)
        {
            _device.Temperature = Math.Round(temperature.Compensated, 2);
        }
    }
}
