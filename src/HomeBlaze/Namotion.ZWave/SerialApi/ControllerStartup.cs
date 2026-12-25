using System.Collections.Frozen;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.ZWave.Diagnostics;
using Namotion.ZWave.Network;
using Namotion.ZWave.Transport;

namespace Namotion.ZWave.SerialApi;

/// <summary>
/// What the controller reports about itself and its network at the connect, from its memory. <paramref name="IsStopConfirmed"/>
/// says whether it acknowledged the STOP of adding and of removing that were sent before its node list was read.
/// <paramref name="HasTransmitReports"/> says whether the controller enabled the transmit report of SendData.
/// </summary>
internal sealed record ControllerInfo(
    string LibraryVersion,
    ZWaveLibraryType LibraryType,
    uint HomeId,
    byte OwnNodeId,
    SerialApiCapabilities SerialApiCapabilities,
    byte[] NodeIds,
    ZWaveControllerCapabilities Capabilities,
    bool IsStopConfirmed,
    bool HasTransmitReports);

/// <summary>The steps of a connect.</summary>
internal static class ControllerStartup
{
    /// <inheritdoc cref="ZWaveController.ConnectAsync"/>
    public static async Task<ZWaveController> ConnectAsync(
        IZWaveTransport transport,
        ZWaveControllerOptions? options,
        ILoggerFactory? loggerFactory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transport);
        options ??= new ZWaveControllerOptions();
        options.Validate();
        if (options.ActiveNodeIds is { } activeNodeIds and not FrozenSet<byte>)
        {
            // A snapshot, so that a caller that changes its set afterwards cannot change it under the dispatch loop.
            options = options with { ActiveNodeIds = activeNodeIds.ToFrozenSet() };
        }

        // Before the transport is opened, so that a factory that throws, such as one disposed at shutdown, leaves no stream open.
        var (driverLogger, logger) = CreateLoggers(transport, loggerFactory ?? NullLoggerFactory.Instance);

        var stream = await OpenAsync(transport, cancellationToken).ConfigureAwait(false);
        var driver = new SerialApiDriver(stream, options, driverLogger);
        ZWaveController? controller = null;
        try
        {
            driver.Start();
            var info = await ReadInfoAsync(driver, options, logger, cancellationToken).ConfigureAwait(false);

            controller = new ZWaveController(driver, options, logger, info);
            await controller.Network.InitializeNodesAsync(info.NodeIds, cancellationToken).ConfigureAwait(false);
            await DeviceDescriptionLookup.ApplyOwnIdentityAsync(controller.Network, info.SerialApiCapabilities.ManufacturerId, info.SerialApiCapabilities.ProductType, info.SerialApiCapabilities.ProductId).ConfigureAwait(false);
            await controller.Network.OpenNodeCacheAsync(info.HomeId, cancellationToken).ConfigureAwait(false);

            // Not awaited: the reads run in the lowest lane of the serial line while the controller is in use.
            controller.LinkDiagnostics?.Start();

            logger.TryLog(
                LogLevel.Information,
                null,
                "Connected to Z-Wave controller {LibraryVersion} with node ID {OwnNodeId} and {NodeCount} nodes.",
                info.LibraryVersion, info.OwnNodeId, controller.Nodes.Count);

            return controller;
        }
        catch
        {
            // Disposing the controller disposes the driver too.
            await (controller?.DisposeAsync() ?? driver.DisposeAsync()).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Creates the loggers of the driver and the controller.</summary>
    /// <exception cref="ZWaveConnectionException">The factory threw, with its exception as the inner exception.</exception>
    private static (ILogger DriverLogger, ILogger ControllerLogger) CreateLoggers(IZWaveTransport transport, ILoggerFactory loggerFactory)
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
    private static async Task<Stream> OpenAsync(IZWaveTransport transport, CancellationToken cancellationToken)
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

    /// <summary>
    /// Reads the controller's version, identity, capabilities and node list. With
    /// <see cref="ZWaveControllerOptions.StopNetworkManagementOnConnect"/>, stops adding and removing before it reads the
    /// node list, so that no device joins or leaves unnoticed afterwards.
    /// </summary>
    /// <exception cref="ZWaveException">A response was invalid.</exception>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    private static async Task<ControllerInfo> ReadInfoAsync(SerialApiDriver driver, ZWaveControllerOptions options, ILogger logger, CancellationToken cancellationToken)
    {
        var version = StartupResponses.ParseControllerVersion(await RequestAsync(FunctionId.GetControllerVersion).ConfigureAwait(false));
        var id = StartupResponses.ParseControllerId(await RequestAsync(FunctionId.GetControllerId).ConfigureAwait(false));
        var serialApiCapabilities = StartupResponses.ParseSerialApiCapabilities(await RequestAsync(FunctionId.GetSerialApiCapabilities).ConfigureAwait(false));
        var isStopConfirmed = options.StopNetworkManagementOnConnect && await TryStopAsync(driver, serialApiCapabilities, options, logger, cancellationToken).ConfigureAwait(false);
        var hasTransmitReports = options.ReadLinkDiagnostics
            && options.StopNetworkManagementOnConnect
            && serialApiCapabilities.Supports(FunctionId.SerialApiSetup)
            && await TransmitReportSetup.TryEnableAsync(driver, serialApiCapabilities, logger, cancellationToken).ConfigureAwait(false);
        var nodeIds = StartupResponses.ParseNodeIds(await RequestAsync(FunctionId.GetSerialApiInitData).ConfigureAwait(false));
        var capabilities = StartupResponses.ParseControllerCapabilities(await RequestAsync(FunctionId.GetControllerCapabilities).ConfigureAwait(false));
        return new ControllerInfo(version.LibraryVersion, version.LibraryType, id.HomeId, id.OwnNodeId, serialApiCapabilities, nodeIds, capabilities, isStopConfirmed, hasTransmitReports);

        async Task<byte[]> RequestAsync(byte function) =>
            (await driver.SendRequestAsync(function, default, cancellationToken).ConfigureAwait(false)).Payload;
    }

    // Sends the STOP of each supported function, both within one limit. Returns false when one is not confirmed, and throws
    // only when the connection failed or the caller canceled.
    private static async Task<bool> TryStopAsync(SerialApiDriver driver, SerialApiCapabilities capabilities, ZWaveControllerOptions options, ILogger logger, CancellationToken cancellationToken)
    {
        using var limit = new CancellationTokenSource(NetworkOperationLimits.StopOnConnect, options.TimeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, cancellationToken);
        var isConfirmed = true;
        foreach (var function in NetworkManagementFrames.GetStoppableFunctions(capabilities))
        {
            try
            {
                await driver.SendWithoutResponseAsync(function, NetworkManagementFrames.Stop(0), claim: null, linked.Token).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is ZWaveTimeoutException or ZWaveControllerException || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                logger.TryLog(LogLevel.Warning, exception, "The Z-Wave controller did not confirm the STOP of function 0x{Function:X2}, so no node can be added or removed in this connection.", function);
                isConfirmed = false;
            }
        }

        return isConfirmed;
    }
}
