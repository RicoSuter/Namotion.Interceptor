using HomeBlaze.Abstractions;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor;
using Namotion.Interceptor.Connectors.Diagnostics;

namespace HomeBlaze.OpcUa;

/// <summary>
/// The subject an <see cref="OwnedConnectorHost{TService}"/> runs a connector for: the state it reports, the
/// configuration it starts from and the instance it builds.
/// </summary>
/// <remarks>
/// Implement explicitly whatever the wrapper does not publish anyway, so owning a connector adds nothing to
/// what the subject shows a user. <see cref="Status"/>, <see cref="StatusMessage"/> and
/// <see cref="IsEnabled"/> are already the generated partial properties.
/// </remarks>
internal interface IConnectorOwner<TService> : IInterceptorSubject
    where TService : class, IHostedService
{
    ServiceStatus Status { get; set; }

    /// <summary>
    /// The text behind <see cref="ServiceStatus.Error"/>, or the connector's last error while it runs without
    /// being operational, and null otherwise.
    /// </summary>
    string? StatusMessage { get; set; }

    /// <summary>Whether a start is wanted, read when the wrapper starts and after a configuration edit.</summary>
    bool IsEnabled { get; }

    /// <summary>What the wrapper calls itself in its own log messages.</summary>
    string LogName { get; }

    /// <summary>The endpoint or path those messages name, so a host running several is readable.</summary>
    string LogTarget { get; }

    /// <summary>
    /// The message to report when the configuration cannot produce an instance, or null when it can.
    /// Read before anything the start path waits for, so an unconfigured wrapper reports at once rather
    /// than sitting in a wait whose result it cannot use.
    /// </summary>
    string? GetConfigurationError();

    /// <summary>
    /// Waits for whatever has to be in place before the instance is built, and returns false when the
    /// start must abandon, which the start then reports as Stopped.
    /// </summary>
    /// <remarks>
    /// Runs with the host's gate held. A stop request, a configuration edit and the wrapper's own stop
    /// cancel the token and then wait for that gate, so the wait has to end promptly on cancellation, also
    /// for work that may itself be waiting for the caller, such as a write through a storage whose worker is
    /// applying a configuration edit.
    /// </remarks>
    ValueTask<bool> WaitUntilStartableAsync(CancellationToken cancellationToken) => new(true);

    /// <summary>
    /// Builds a new instance. Invoked by every start, so it reads the configuration each time rather than
    /// capturing a snapshot.
    /// </summary>
    TService CreateInstance();

    /// <summary>The diagnostics of <paramref name="instance"/>, whose change signal wakes the diagnostics loop.</summary>
    ConnectorDiagnostics GetDiagnostics(TService instance);

    /// <summary>Publishes the running instance's diagnostics.</summary>
    void ApplyDiagnostics(TService instance);

    /// <summary>Clears those diagnostics, which read null whenever nothing is running.</summary>
    void ResetDiagnostics();

    /// <summary>
    /// Drops what the instance published into the subject beyond its diagnostics, for a wrapper that
    /// publishes anything else. Called once nothing is running any more: after a stop and after a start
    /// that failed or was abandoned.
    /// </summary>
    void DropInstanceState()
    {
    }
}
