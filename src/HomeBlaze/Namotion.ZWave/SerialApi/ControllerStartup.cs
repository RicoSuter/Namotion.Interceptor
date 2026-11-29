using Microsoft.Extensions.Logging;
using Namotion.ZWave.Transport;

namespace Namotion.ZWave.SerialApi;

/// <summary>What the controller reports about itself and its network at the connect, from its memory.</summary>
internal sealed record ControllerInfo(
    string LibraryVersion,
    ZWaveLibraryType LibraryType,
    uint HomeId,
    byte OwnNodeId,
    SerialApiCapabilities SerialApiCapabilities,
    byte[] NodeIds,
    ZWaveControllerCapabilities Capabilities);

/// <summary>The steps of a connect before the controller object exists.</summary>
internal static class ControllerStartup
{
    /// <summary>Creates the loggers of the driver and the controller.</summary>
    /// <exception cref="ZWaveConnectionException">The factory threw, with its exception as the inner exception.</exception>
    public static (ILogger DriverLogger, ILogger ControllerLogger) CreateLoggers(IZWaveTransport transport, ILoggerFactory loggerFactory)
    {
        try
        {
            return (loggerFactory.CreateLogger<SerialApiDriver>(), loggerFactory.CreateLogger<ZWaveController>());
        }
        catch (Exception exception)
        {
            throw new ZWaveConnectionException($"Creating the loggers of the connection to the Z-Wave controller on {transport} failed.", exception);
        }
    }

    /// <summary>Opens the transport.</summary>
    /// <exception cref="ZWaveConnectionException">The transport could not be opened, with its exception as the inner exception.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<Stream> OpenAsync(IZWaveTransport transport, CancellationToken cancellationToken)
    {
        try
        {
            return await transport.OpenAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not ZWaveConnectionException
            && (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested))
        {
            // Also an OperationCanceledException the caller did not cause, so that only the caller's cancellation ends a reconnect loop.
            throw new ZWaveConnectionException($"Opening the connection to the Z-Wave controller on {transport} failed.", exception);
        }
    }

    /// <summary>Reads the controller's version, identity, capabilities and node list.</summary>
    /// <exception cref="ZWaveException">A response was invalid.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<ControllerInfo> ReadInfoAsync(SerialApiDriver driver, CancellationToken cancellationToken)
    {
        var version = StartupResponses.ParseControllerVersion(await RequestAsync(FunctionId.GetControllerVersion).ConfigureAwait(false));
        var id = StartupResponses.ParseControllerId(await RequestAsync(FunctionId.GetControllerId).ConfigureAwait(false));
        var serialApiCapabilities = StartupResponses.ParseSerialApiCapabilities(await RequestAsync(FunctionId.GetSerialApiCapabilities).ConfigureAwait(false));
        var nodeIds = StartupResponses.ParseNodeIds(await RequestAsync(FunctionId.GetSerialApiInitData).ConfigureAwait(false));
        var capabilities = StartupResponses.ParseControllerCapabilities(await RequestAsync(FunctionId.GetControllerCapabilities).ConfigureAwait(false));
        return new ControllerInfo(version.LibraryVersion, version.LibraryType, id.HomeId, id.OwnNodeId, serialApiCapabilities, nodeIds, capabilities);

        async Task<byte[]> RequestAsync(byte function) =>
            (await driver.SendRequestAsync(function, default, cancellationToken).ConfigureAwait(false)).Payload;
    }
}
