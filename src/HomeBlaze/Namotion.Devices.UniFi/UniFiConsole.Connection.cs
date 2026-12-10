using HomeBlaze.Abstractions;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Devices.UniFi.Client;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking.Parent;

namespace Namotion.Devices.UniFi;

public partial class UniFiConsole
{
    private const int MaximumConsecutivePollFailures = 3;
    private const string UnsavedCertificateWarning = "The trusted certificate could not be saved and is trusted anew after a restart.";

    private static readonly TimeSpan InitialApiKeyRetryDelay = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan MaximumApiKeyRetryDelay = TimeSpan.FromHours(2);

    // Read and written by the polling loop only.
    private string? _stateHostAddress;
    private string? _stateSiteId;
    private string? _unsavedPublicKeyPin;
    private bool _isKnownClientsLoaded;
    private bool _isMissingKnownClientPathLogged;
    private bool _isSnapshotApplied;
    private TimeSpan _apiKeyRetryDelay = InitialApiKeyRetryDelay;

    /// <summary>
    /// Creates the connection for the options instead of <see cref="UniFiConnection.Create"/>. Set before the subject starts.
    /// </summary>
    internal Func<UniFiConnectionOptions, UniFiConnection>? ConnectionFactory { get; set; }

    private string? CertificateWarning =>
        _unsavedPublicKeyPin is not null && PublicKeyPin == _unsavedPublicKeyPin ? UnsavedCertificateWarning : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var hostAddress = UpdateHostAddress();
            LoadKnownClients();
            if (hostAddress is null)
            {
                IsConnected = false;
                Status = ServiceStatus.Stopped;
                StatusMessage = UniFiStatusMessages.NoHostAddress;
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

            var apiKey = ApiKey;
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

        IsConnected = false;
        Status = ServiceStatus.Stopped;
        StatusMessage = null;

        // The loop has ended, so no snapshot is applied concurrently.
        if (_isSnapshotApplied)
        {
            SaveKnownClients();
        }
    }

    /// <summary>
    /// Creates the known client store when none is set and the subject has a data directory and a canonical path, and
    /// restores the clients of its file once the store exists. A subject created at runtime starts before it has a
    /// parent and so a canonical path, so this runs before every connection and every applied poll until it succeeds.
    /// </summary>
    private void LoadKnownClients()
    {
        if (_isKnownClientsLoaded)
        {
            return;
        }

        try
        {
            if (TryGetKnownClientStore() is not { } store)
            {
                return;
            }

            _isKnownClientsLoaded = true;
            var file = store.Load(out var isCorrupt);
            if (isCorrupt)
            {
                _logger.LogWarning("UniFi console {HostAddress}: the known client file is unreadable or corrupt; the clients seen before are not restored.", HostAddress);
            }

            if (file.Clients.Count > 0)
            {
                RestoreKnownClientsOfSite(file);
            }
        }
        catch (Exception exception)
        {
            _isKnownClientsLoaded = true;
            _logger.LogError(exception, "UniFi console {HostAddress}: loading the known clients failed.", HostAddress);
        }
    }

    /// <returns>The known client store, created when none is set yet; null while the subject has no data directory or
    /// no canonical path.</returns>
    private IUniFiKnownClientStore? TryGetKnownClientStore()
    {
        if (KnownClientStore is { } store)
        {
            return store;
        }

        KnownClientStore = UniFiKnownClientStore.TryCreate(this, out var hasDataDirectory);
        if (KnownClientStore is null && hasDataDirectory && !_isMissingKnownClientPathLogged)
        {
            _isMissingKnownClientPathLogged = true;
            _logger.LogInformation("UniFi console {HostAddress}: the subject has no path yet, so the known clients are kept once it has one.", HostAddress);
        }

        return KnownClientStore;
    }

    /// <summary>
    /// Restores the clients of the file unless a site is resolved already and the file was written for another one.
    /// </summary>
    private void RestoreKnownClientsOfSite(KnownClientFile file)
    {
        var fileSiteId = file.SiteId ?? string.Empty;
        if (_stateSiteId is null)
        {
            RestoreKnownClients(file);

            // Compared with the resolved site, which discards the clients of another site.
            _stateSiteId = fileSiteId;
        }
        else if (string.Equals(_stateSiteId, fileSiteId, StringComparison.Ordinal))
        {
            RestoreKnownClients(file);
        }

        // Otherwise the clients of the other site are discarded, and the save of the next applied poll, pending since
        // the site was set, replaces the file.
    }

    /// <returns>The configured host address, or null when none is configured. Clears the state of the previous
    /// console when the address changed.</returns>
    private string? UpdateHostAddress()
    {
        var hostAddress = NullIfBlank(HostAddress);
        var stateHostAddress = hostAddress ?? string.Empty;
        if (_stateHostAddress is not null && stateHostAddress != _stateHostAddress)
        {
            ClearConsoleState();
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
            Status = ServiceStatus.Starting;
            StatusMessage = "Connecting...";
            var options = new UniFiConnectionOptions(hostAddress, apiKey, NullIfBlank(PublicKeyPin));
            try
            {
                connection = ConnectionFactory?.Invoke(options) ?? UniFiConnection.Create(options, _logger);
            }
            catch (ArgumentException exception)
            {
                _logger.LogWarning(exception, "UniFi console {HostAddress}: the host address is invalid.", hostAddress);
                SetError(UniFiConnectionCheck.InvalidHostAddressMessage);
                return Timeout.InfiniteTimeSpan;
            }

            await connection.GetApplicationVersionAsync(stoppingToken);
            _apiKeyRetryDelay = InitialApiKeyRetryDelay;
            await TrustCertificateAsync(connection, stoppingToken);

            var sites = await connection.GetSitesAsync(stoppingToken);
            if (!UniFiSiteResolver.TryResolve(sites, Site, out var siteId, out var siteError))
            {
                _logger.LogWarning("UniFi console {HostAddress}: {Message}", hostAddress, siteError);
                SetError(siteError);
                return EffectiveRetryInterval;
            }

            ApplySite(siteId.ToString());
            Status = ServiceStatus.Running;
            StatusMessage = CertificateWarning;
            await RunPollingLoopAsync(connection, siteId, stoppingToken);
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
            return EffectiveRetryInterval;
        }
        finally
        {
            IsConnected = false;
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
        SiteId = siteId;
        if (isOtherSite)
        {
            ClearConsoleState();
            SaveKnownClients();
        }
    }

    private void ClearConsoleState()
    {
        Devices = new Dictionary<string, UniFiDevice>(StringComparer.Ordinal);
        Clients = new Dictionary<string, UniFiClient>(StringComparer.Ordinal);
        Networks = new Dictionary<string, UniFiNetwork>(StringComparer.Ordinal);
        WifiNetworks = new Dictionary<string, UniFiWifiNetwork>(StringComparer.Ordinal);
        ApplicationVersion = null;
        MacAddress = null;
        RemoteClientCount = 0;
        PresentedPublicKeyPin = null;
        PresentedCertificateFingerprint = null;
        LastUpdated = null;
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
        PresentedPublicKeyPin = exception.PresentedPublicKeyPin;
        PresentedCertificateFingerprint = exception.Fingerprint;
        SetError(exception.Message);
    }

    private async Task RunPollingLoopAsync(UniFiConnection connection, Guid siteId, CancellationToken stoppingToken)
    {
        var failures = 0;
        while (true)
        {
            try
            {
                var snapshot = await UniFiPoller.PollAsync(connection, siteId, stoppingToken);
                LoadKnownClients();
                ApplySnapshot(snapshot);
                _isSnapshotApplied = true;
                failures = 0;
                IsConnected = true;
                StatusMessage = CertificateWarning;
                TryApplyDevicePaths();
            }
            catch (Exception exception) when (IsTolerated(exception, stoppingToken))
            {
                failures++;
                if (failures >= MaximumConsecutivePollFailures)
                {
                    throw;
                }

                StatusMessage = $"Data may be stale ({failures} of {MaximumConsecutivePollFailures}): {UniFiStatusMessages.Describe(exception)}";
                _logger.LogWarning(
                    exception,
                    "UniFi console poll failed ({FailureCount} in a row, connection reset after {MaximumFailureCount}).",
                    failures,
                    MaximumConsecutivePollFailures);
            }

            if (await WaitForConfigurationChangeAsync(EffectivePollingInterval, stoppingToken))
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

    private async Task TrustCertificateAsync(UniFiConnection connection, CancellationToken cancellationToken)
    {
        PresentedPublicKeyPin = null;
        PresentedCertificateFingerprint = null;
        if (NullIfBlank(PublicKeyPin) is not null)
        {
            await RetryUnsavedCertificateAsync(cancellationToken);
            return;
        }

        if (connection.TrustedPublicKeyPin is not { } trustedPin)
        {
            return;
        }

        PublicKeyPin = trustedPin;
        _logger.LogInformation("Trusting the certificate key {PublicKeyPin} of UniFi console {HostAddress} on first use.", trustedPin, HostAddress);

        var isWritten = await TryWriteConfigurationAsync(cancellationToken);
        _unsavedPublicKeyPin = isWritten ? null : trustedPin;
        if (!isWritten)
        {
            _logger.LogWarning("The trusted certificate key of UniFi console {HostAddress} could not be saved.", HostAddress);
        }
    }

    /// <summary>
    /// Saves a key trusted earlier that could not be saved then, so the warning ends once a writer stores it.
    /// </summary>
    private async Task RetryUnsavedCertificateAsync(CancellationToken cancellationToken)
    {
        if (_unsavedPublicKeyPin is null)
        {
            return;
        }

        if (_unsavedPublicKeyPin != PublicKeyPin || await TryWriteConfigurationAsync(cancellationToken))
        {
            _unsavedPublicKeyPin = null;
        }
    }

    /// <returns>Whether a configuration writer stored the configuration.</returns>
    private async Task<bool> TryWriteConfigurationAsync(CancellationToken cancellationToken)
    {
        var writer = this.TryGetFirstParent<IConfigurationWriter>();
        if (writer is null)
        {
            return false;
        }

        try
        {
            return await writer.WriteConfigurationAsync(this, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Writing the configuration of UniFi console {HostAddress} failed.", HostAddress);
            return false;
        }
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private void SetError(string message)
    {
        IsConnected = false;
        Status = ServiceStatus.Error;
        StatusMessage = message;
    }
}
