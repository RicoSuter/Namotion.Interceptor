using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Devices.UniFi.Client;
using Namotion.Devices.UniFi.Client.Errors;
using Namotion.Devices.UniFi.KnownClients;
using Namotion.Devices.UniFi.Merge;
using Namotion.Devices.UniFi.Setup;

namespace Namotion.Devices.UniFi.Connection;

/// <summary>
/// The background loop of a <see cref="UniFiConsole"/>: connects with its configuration, polls its site and applies
/// every poll to it until the configuration changes, the service stops or the connection fails, then connects again.
/// </summary>
internal sealed class UniFiConnectionLoop
{
    private const int MaximumConsecutivePollFailures = 3;

    private static readonly TimeSpan InitialApiKeyRetryDelay = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan MaximumApiKeyRetryDelay = TimeSpan.FromHours(2);

    private readonly UniFiConsole _console;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _configurationChanged = new(0, 1);
    private readonly UniFiCertificateTrust _certificateTrust;
    private readonly UniFiClientDeviceLinker _deviceLinker;

    // Read and written by the polling loop only.
    private string? _stateHostAddress;
    private string? _stateSiteId;
    private bool _isKnownClientsLoaded;
    private IUniFiKnownClientStore? _dataDirectoryStore;
    private bool _isDataDirectoryFailureLogged;
    private bool _isSnapshotApplied;
    private TimeSpan _apiKeyRetryDelay = InitialApiKeyRetryDelay;

    public UniFiConnectionLoop(UniFiConsole console, ILogger logger)
    {
        _console = console;
        _logger = logger;
        _certificateTrust = new UniFiCertificateTrust(console, logger);
        _deviceLinker = new UniFiClientDeviceLinker(console, logger);
    }

    /// <summary>
    /// Ends the current wait of the loop, or the next one, so the loop reads the configuration again.
    /// </summary>
    public void NotifyConfigurationChanged()
    {
        try
        {
            _configurationChanged.Release();
        }
        catch (SemaphoreFullException)
        {
            // A change is already pending.
        }
    }

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        ReleaseDataDirectoryStore();
        while (!stoppingToken.IsCancellationRequested)
        {
            var hostAddress = UpdateHostAddress();
            if (!await TryRestoreKeptKnownClientsAsync(stoppingToken))
            {
                break;
            }

            if (hostAddress is null)
            {
                _console.IsConnected = false;
                _console.Status = ServiceStatus.Stopped;
                _console.StatusMessage = UniFiStatusMessages.NoHostAddress;
                await WaitForConfigurationChangeAsync(Timeout.InfiniteTimeSpan, stoppingToken);
                continue;
            }

            // The dialogs validate the address, but a value written another way must not send the API key elsewhere.
            if (!UniFiConnectionCheck.TryNormalizeHostAddress(hostAddress, out var normalizedHostAddress))
            {
                SetError(UniFiConnectionCheck.InvalidHostAddressMessage);
                await WaitForConfigurationChangeAsync(Timeout.InfiniteTimeSpan, stoppingToken);
                continue;
            }

            var apiKey = _console.ApiKey;
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                SetError(UniFiStatusMessages.NoApiKey);
                await WaitForConfigurationChangeAsync(Timeout.InfiniteTimeSpan, stoppingToken);
                continue;
            }

            if (await ConnectAndPollAsync(normalizedHostAddress, apiKey, stoppingToken) is { } retryDelay &&
                await WaitForConfigurationChangeAsync(retryDelay, stoppingToken))
            {
                _apiKeyRetryDelay = InitialApiKeyRetryDelay;
            }
        }

        _console.IsConnected = false;
        _console.Status = ServiceStatus.Stopped;
        _console.StatusMessage = null;

        // The loop has ended, so no snapshot is applied concurrently.
        if (_isSnapshotApplied)
        {
            _console.KnownClients.Save();
        }
    }

    // The folder of an earlier run may have gone to another instance since its stop, so each run requests it again.
    private void ReleaseDataDirectoryStore()
    {
        if (_dataDirectoryStore is not null && ReferenceEquals(_console.KnownClientStore, _dataDirectoryStore))
        {
            _console.KnownClientStore = null;
        }

        _dataDirectoryStore = null;
    }

    internal static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Restores the clients of a console that keeps them already, before it connects. Getting the first data folder
    /// rewrites the configuration, which a console that never polls must not cause, so the others get theirs before
    /// the first applied poll.
    /// </summary>
    /// <returns>False when the service stopped meanwhile.</returns>
    private async Task<bool> TryRestoreKeptKnownClientsAsync(CancellationToken stoppingToken)
    {
        if (_console.KnownClientStore is null && _console.DataDirectoryId is null)
        {
            return true;
        }

        try
        {
            await LoadKnownClientsAsync(stoppingToken);
            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// Creates the known client store when none is set and the subject has a data folder, and restores the clients of
    /// its file once the store exists, once per instance. A subject created at runtime can start before it has a data
    /// folder, so this runs until it succeeds.
    /// </summary>
    private async Task LoadKnownClientsAsync(CancellationToken stoppingToken)
    {
        if (await TryGetKnownClientStoreAsync(stoppingToken) is not { } store || _isKnownClientsLoaded)
        {
            return;
        }

        _isKnownClientsLoaded = true;
        try
        {
            var file = store.Load(out var isCorrupt);
            if (isCorrupt)
            {
                _logger.LogWarning("UniFi console {HostAddress}: the known client file is unreadable or corrupt; the clients seen before are not restored.", _console.HostAddress);
            }

            if (file.Clients.Count > 0)
            {
                RestoreKnownClientsOfSite(file);
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "UniFi console {HostAddress}: loading the known clients failed.", _console.HostAddress);
        }
    }

    /// <returns>The known client store, created when none is set yet; null while the subject has no data folder or it
    /// cannot be gotten.</returns>
    private async Task<IUniFiKnownClientStore?> TryGetKnownClientStoreAsync(CancellationToken stoppingToken)
    {
        if (_console.KnownClientStore is { } store)
        {
            return store;
        }

        try
        {
            if (await _console.GetDataDirectoryAsync(stoppingToken) is { } directory)
            {
                _dataDirectoryStore = new UniFiKnownClientStore(Path.Combine(directory, UniFiKnownClientStore.FileName));
                _console.KnownClientStore = _dataDirectoryStore;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            if (!_isDataDirectoryFailureLogged)
            {
                _isDataDirectoryFailureLogged = true;
                _logger.LogWarning(exception, "UniFi console {HostAddress}: getting the data folder failed, so the known clients are not kept until it succeeds.", _console.HostAddress);
            }
        }

        return _console.KnownClientStore;
    }

    /// <summary>
    /// Restores the clients of the file unless a site is resolved already and the file was written for another one.
    /// </summary>
    private void RestoreKnownClientsOfSite(KnownClientFile file)
    {
        var fileSiteId = file.SiteId ?? string.Empty;
        _stateSiteId ??= fileSiteId;

        // The clients of another site are discarded; the save of the next applied poll, pending since the site was set,
        // replaces the file.
        if (string.Equals(_stateSiteId, fileSiteId, StringComparison.Ordinal))
        {
            _console.KnownClients.Restore(file);
        }
    }

    /// <returns>The configured host address, or null when none is configured. Clears the state of the previous
    /// console when the address changed.</returns>
    private string? UpdateHostAddress()
    {
        var hostAddress = NullIfBlank(_console.HostAddress);
        var stateHostAddress = hostAddress ?? string.Empty;
        if (_stateHostAddress is not null && stateHostAddress != _stateHostAddress)
        {
            _console.ClearConsoleState();
        }

        _stateHostAddress = stateHostAddress;
        return hostAddress;
    }

    /// <summary>
    /// Connects and polls until the configuration changes, the service stops or the connection fails. The
    /// connection is disposed before this returns.
    /// </summary>
    /// <returns>How long to wait for a configuration change before the next attempt, or null to reconnect at once.</returns>
    private async Task<TimeSpan?> ConnectAndPollAsync(string hostAddress, string apiKey, CancellationToken stoppingToken)
    {
        UniFiConnection? connection = null;
        try
        {
            _console.Status = ServiceStatus.Starting;
            _console.StatusMessage = "Connecting...";
            var options = new UniFiConnectionOptions(hostAddress, apiKey, NullIfBlank(_console.PublicKeyPin));
            try
            {
                connection = _console.ConnectionFactory?.Invoke(options) ?? UniFiConnection.Create(options, _logger);
            }
            catch (ArgumentException exception)
            {
                _logger.LogWarning(exception, "UniFi console {HostAddress}: the host address is invalid.", hostAddress);
                SetError(UniFiConnectionCheck.InvalidHostAddressMessage);
                return Timeout.InfiniteTimeSpan;
            }

            await connection.GetApplicationVersionAsync(stoppingToken);
            _apiKeyRetryDelay = InitialApiKeyRetryDelay;
            await _certificateTrust.TrustAsync(connection, stoppingToken);

            var sites = await connection.GetSitesAsync(stoppingToken);
            if (!UniFiSiteResolver.TryResolve(sites, _console.Site, out var site, out var siteError))
            {
                _logger.LogWarning("UniFi console {HostAddress}: {Message}", hostAddress, siteError);
                SetError(siteError);
                return _console.EffectiveRetryInterval;
            }

            ApplySite(site.Id.ToString());
            _console.Status = ServiceStatus.Running;
            _console.StatusMessage = _certificateTrust.Warning;
            await RunPollingLoopAsync(connection, site, stoppingToken);
            return null;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return null;
        }
        catch (UniFiAuthenticationException)
        {
            return OnApiKeyRejected(hostAddress);
        }
        catch (UniFiCertificateException exception)
        {
            OnCertificateRejected(hostAddress, exception);
            return Timeout.InfiniteTimeSpan;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "UniFi console {HostAddress} connection failed.", hostAddress);
            SetError(UniFiStatusMessages.Describe(exception));
            return _console.EffectiveRetryInterval;
        }
        finally
        {
            _console.IsConnected = false;
            connection?.Dispose();
        }
    }

    /// <summary>
    /// Clears the state of another site, and the restored clients of a file written for another site, and saves the
    /// known clients for the resolved one.
    /// </summary>
    private void ApplySite(string siteId)
    {
        var isOtherSite = _stateSiteId is not null && !string.Equals(_stateSiteId, siteId, StringComparison.Ordinal);
        _stateSiteId = siteId;
        _console.KnownClients.SiteId = siteId;
        if (isOtherSite)
        {
            _console.ClearConsoleState();
            _console.KnownClients.Save();
        }
    }

    /// <returns>How long to wait before the next attempt.</returns>
    private TimeSpan OnApiKeyRejected(string hostAddress)
    {
        // The key stays rejected until someone changes it, so the next attempt waits long unless the configuration changes.
        var retryDelay = _apiKeyRetryDelay;
        var doubled = retryDelay * 2;
        _apiKeyRetryDelay = doubled > MaximumApiKeyRetryDelay ? MaximumApiKeyRetryDelay : doubled;
        _logger.LogWarning("UniFi console {HostAddress} rejected the API key; retrying in {RetryDelay}.", hostAddress, retryDelay);
        SetError(UniFiStatusMessages.ApiKeyRejected);
        return retryDelay;
    }

    private void OnCertificateRejected(string hostAddress, UniFiCertificateException exception)
    {
        _logger.LogWarning("UniFi console {HostAddress} presented the untrusted certificate key {PublicKeyPin}.", hostAddress, exception.PresentedPublicKeyPin);
        _console.PresentedPublicKeyPin = exception.PresentedPublicKeyPin;
        _console.PresentedCertificateFingerprint = exception.Fingerprint;
        SetError(exception.Message);
    }

    private async Task RunPollingLoopAsync(UniFiConnection connection, UniFiSite site, CancellationToken stoppingToken)
    {
        var failures = 0;
        while (true)
        {
            try
            {
                var snapshot = await UniFiPoller.PollAsync(connection, site, stoppingToken);
                await LoadKnownClientsAsync(stoppingToken);
                _console.SnapshotMerger.Apply(snapshot);
                _isSnapshotApplied = true;
                failures = 0;
                _console.IsConnected = true;
                _console.StatusMessage = _certificateTrust.Warning;
                _deviceLinker.TryApplyDevicePaths();
            }
            catch (Exception exception) when (IsTolerated(exception, stoppingToken))
            {
                failures++;
                if (failures >= MaximumConsecutivePollFailures)
                {
                    throw;
                }

                _console.StatusMessage = $"Data may be stale ({failures} of {MaximumConsecutivePollFailures}): {UniFiStatusMessages.Describe(exception)}";
                _logger.LogWarning(
                    exception,
                    "UniFi console poll failed ({FailureCount} in a row, connection reset after {MaximumFailureCount}).",
                    failures,
                    MaximumConsecutivePollFailures);
            }

            if (await WaitForConfigurationChangeAsync(_console.EffectivePollingInterval, stoppingToken))
            {
                return;
            }

            stoppingToken.ThrowIfCancellationRequested();
        }
    }

    /// <returns>Whether a failed poll only makes the data stale; the others end the connection at once.</returns>
    private static bool IsTolerated(Exception exception, CancellationToken stoppingToken) =>
        exception is not (UniFiAuthenticationException or UniFiCertificateException or UniFiPermissionException) &&
        !(exception is OperationCanceledException && stoppingToken.IsCancellationRequested);

    /// <returns>True when the configuration changed within <paramref name="timeout"/>, measured on <see cref="UniFiConsole.TimeProvider"/>.</returns>
    private async Task<bool> WaitForConfigurationChangeAsync(TimeSpan timeout, CancellationToken stoppingToken)
    {
        if (timeout == Timeout.InfiniteTimeSpan)
        {
            try
            {
                await _configurationChanged.WaitAsync(stoppingToken);
                return true;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return false;
            }
        }

        // A canceled wait never takes the semaphore, so a change released after the timeout stays pending for the next wait.
        using var timeoutSource = new CancellationTokenSource(timeout, _console.TimeProvider);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeoutSource.Token);
        try
        {
            await _configurationChanged.WaitAsync(linkedSource.Token);
            return true;
        }
        catch (OperationCanceledException) when (linkedSource.IsCancellationRequested)
        {
            return false;
        }
    }

    private void SetError(string message)
    {
        _console.IsConnected = false;
        _console.Status = ServiceStatus.Error;
        _console.StatusMessage = message;
    }
}
