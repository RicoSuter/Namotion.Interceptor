using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>The Gets of the interview, which treat a missing report as null instead of a failure.</summary>
internal static class InterviewRequests
{
    /// <summary>
    /// Sends a Get to the endpoint and returns its report, or null when no report that <paramref name="predicate"/>
    /// accepts arrived within <see cref="ZWaveControllerOptions.ReportTimeout"/>.
    /// </summary>
    /// <exception cref="ZWaveTimeoutException">The controller did not answer in time.</exception>
    /// <exception cref="ZWaveTransmitException">The node did not acknowledge the Get.</exception>
    /// <exception cref="ZWaveControllerException">The controller rejected the request.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="ObjectDisposedException">The network was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<TReport?> GetOrNullAsync<TReport>(ZWaveEndpoint endpoint, IZWaveCommand request, Func<TReport, bool>? predicate, CancellationToken cancellationToken)
        where TReport : class, IZWaveCommand<TReport> =>
        (TReport?)await endpoint.Node.SendQueue.GetAsync(endpoint, request, predicate, returnsNullOnTimeout: true, cancellationToken).ConfigureAwait(false);
}
