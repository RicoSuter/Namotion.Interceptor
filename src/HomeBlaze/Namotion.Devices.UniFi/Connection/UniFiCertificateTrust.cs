using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Devices.UniFi.Client;
using Namotion.Interceptor.Tracking.Parent;

namespace Namotion.Devices.UniFi.Connection;

/// <summary>
/// Trusts the certificate key a <see cref="UniFiConsole"/> presents on first use and saves it to the configuration,
/// retrying the save of a key that could not be saved. Called by the polling loop only.
/// </summary>
internal sealed class UniFiCertificateTrust
{
    private const string UnsavedCertificateWarning = "The trusted certificate could not be saved and is trusted anew after a restart.";

    private readonly UniFiConsole _console;
    private readonly ILogger _logger;

    // Read and written by the polling loop only.
    private string? _unsavedPublicKeyPin;

    public UniFiCertificateTrust(UniFiConsole console, ILogger logger)
    {
        _console = console;
        _logger = logger;
    }

    /// <summary>
    /// The status message while the trusted key could not be saved, otherwise null.
    /// </summary>
    public string? Warning =>
        _unsavedPublicKeyPin is not null && _console.PublicKeyPin == _unsavedPublicKeyPin ? UnsavedCertificateWarning : null;

    public async Task TrustAsync(UniFiConnection connection, CancellationToken cancellationToken)
    {
        _console.PresentedPublicKeyPin = null;
        _console.PresentedCertificateFingerprint = null;
        if (UniFiConnectionLoop.NullIfBlank(_console.PublicKeyPin) is not null)
        {
            await RetryUnsavedCertificateAsync(cancellationToken);
            return;
        }

        if (connection.TrustedPublicKeyPin is not { } trustedPin)
        {
            return;
        }

        _console.PublicKeyPin = trustedPin;
        _logger.LogInformation("Trusting the certificate key {PublicKeyPin} of UniFi console {HostAddress} on first use.", trustedPin, _console.HostAddress);

        var isWritten = await TryWriteConfigurationAsync(cancellationToken);
        _unsavedPublicKeyPin = isWritten ? null : trustedPin;
        if (!isWritten)
        {
            _logger.LogWarning("The trusted certificate key of UniFi console {HostAddress} could not be saved.", _console.HostAddress);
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

        if (_unsavedPublicKeyPin != _console.PublicKeyPin || await TryWriteConfigurationAsync(cancellationToken))
        {
            _unsavedPublicKeyPin = null;
        }
    }

    /// <returns>Whether a configuration writer stored the configuration.</returns>
    private async Task<bool> TryWriteConfigurationAsync(CancellationToken cancellationToken)
    {
        var writer = _console.TryGetFirstParent<IConfigurationWriter>();
        if (writer is null)
        {
            return false;
        }

        try
        {
            return await writer.WriteConfigurationAsync(_console, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(exception, "Writing the configuration of UniFi console {HostAddress} failed.", _console.HostAddress);
            return false;
        }
    }
}
