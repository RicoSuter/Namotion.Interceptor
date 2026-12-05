using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.NodeCache;
using Namotion.ZWave.Transport;

namespace Namotion.ZWave.Probe;

/// <summary>What the probe found.</summary>
/// <param name="Nodes">The nodes of the network, readable after the connection closed.</param>
/// <param name="SentFrames">The frames sent to devices, in their order.</param>
internal sealed record ZWaveProbeResult(IReadOnlyDictionary<byte, ZWaveNode> Nodes, IReadOnlyList<SentFrame> SentFrames)
{
    /// <summary>The number of SendData and RequestNodeInfo frames written.</summary>
    public int FramesSentToDevices => SentFrames.Count;
}

/// <summary>
/// Connects to a controller, lists its nodes, interviews the nodes of <see cref="ZWaveProbeOptions.InterviewNodeIds"/>
/// without changing the wake-up destination, and writes every received command until the listen time ends. A filter on
/// the serial stream lets only Gets, No Operation and RequestNodeInfo reach those nodes and nothing reach any other node.
/// The home ID is never written.
/// </summary>
internal static class ZWaveProbe
{
    /// <summary>Runs the probe on the serial port of the options. Cancellation ends the listening early.</summary>
    /// <exception cref="ZWaveConnectionException">The connection failed, also when the filter blocked a frame.</exception>
    /// <exception cref="ZWaveException">The controller did not answer as expected.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled during the connect.</exception>
    public static Task<ZWaveProbeResult> RunAsync(ZWaveProbeOptions options, ILoggerFactory loggerFactory, TextWriter output, CancellationToken cancellationToken) =>
        RunAsync(new SerialTransport(options.Port), options, loggerFactory, output, cancellationToken);

    /// <inheritdoc cref="RunAsync(ZWaveProbeOptions, ILoggerFactory, TextWriter, CancellationToken)"/>
    internal static async Task<ZWaveProbeResult> RunAsync(IZWaveTransport transport, ZWaveProbeOptions options, ILoggerFactory loggerFactory, TextWriter output, CancellationToken cancellationToken)
    {
        output = TextWriter.Synchronized(output);
        var timeProvider = options.TimeProvider;
        var start = timeProvider.GetTimestamp();
        string Stamp() => string.Create(CultureInfo.InvariantCulture, $"[{timeProvider.GetElapsedTime(start).TotalSeconds,8:F3} s]");

        var sentFrames = new ConcurrentQueue<SentFrame>();
        var guard = new ReadOnlyGuardTransport(transport, options.InterviewNodeIds, frame =>
        {
            sentFrames.Enqueue(frame);
            output.WriteLine($"{Stamp()} -> node {frame.NodeId}: {frame.Description}");
        });

        var isInterviewing = options.InterviewNodeIds.Count > 0;
        var controllerOptions = new ZWaveControllerOptions
        {
            ActiveNodeIds = options.InterviewNodeIds,
            SetWakeUpDestination = false,
            ConfigureLifeline = false,
            NodeCache = isInterviewing && options.CacheDirectory is { } directory ? new JsonFileNodeCache(directory) : null,
            TimeProvider = timeProvider
        };

        var controller = await ZWaveController.ConnectAsync(guard, controllerOptions, loggerFactory, cancellationToken).ConfigureAwait(false);
        await using (controller.ConfigureAwait(false))
        {
            await output.WriteLineAsync($"{Stamp()} Connected.").ConfigureAwait(false);
            WriteIntroduction(output, controller, options, controllerOptions.NodeCache is not null);

            controller.NodeStatusChanged += (_, args) => output.WriteLine($"{Stamp()} Node {args.Node.Id} is {args.Status} (was {args.PreviousStatus}).");
            controller.InterviewStageChanged += (_, args) => output.WriteLine($"{Stamp()} Node {args.Node.Id} completed the interview stage {args.Stage}.");
            controller.CommandReceived += (_, args) =>
                output.WriteLine($"{Stamp()} <- node {args.Node.Id} endpoint {args.Received.Endpoint}: {ProbeFormatter.DescribeCommand(args.Received.Command)}");
            if (isInterviewing)
            {
                controller.StartInterview();
            }

            await ListenAsync(controller, options, output, cancellationToken).ConfigureAwait(false);

            await output.WriteLineAsync($"{Stamp()} Listening ended.").ConfigureAwait(false);
            var frames = sentFrames.ToArray();
            WriteSummary(output, controller, frames);
            return new ZWaveProbeResult(controller.Nodes, frames);
        }
    }

    // Ends after the listen time or on cancellation; a failed connection throws.
    private static async Task ListenAsync(ZWaveController controller, ZWaveProbeOptions options, TextWriter output, CancellationToken cancellationToken)
    {
        var listening = Task.Delay(options.ListenTime, options.TimeProvider, cancellationToken);
        if (await Task.WhenAny(listening, controller.Completion).ConfigureAwait(false) == controller.Completion)
        {
            await controller.Completion.ConfigureAwait(false);
            return;
        }

        try
        {
            await listening.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await output.WriteLineAsync("Canceled.").ConfigureAwait(false);
        }
    }

    private static void WriteIntroduction(TextWriter output, ZWaveController controller, ZWaveProbeOptions options, bool hasNodeCache)
    {
        output.WriteLine($"Controller: {controller.LibraryVersion} ({controller.LibraryType}), Serial API {controller.SerialApiVersion}, manufacturer 0x{controller.ManufacturerId:X4}, product type 0x{controller.ProductType:X4}, product 0x{controller.ProductId:X4}");
        output.WriteLine($"Home ID: {(controller.HomeId == 0 ? "not set" : "set (redacted)")}, own node ID {controller.OwnNodeId}, capabilities {controller.Capabilities}");
        if (controller.Nodes.TryGetValue(controller.OwnNodeId, out var own) && own.DeviceDescription is { } description)
        {
            output.WriteLine($"Controller device: {description.Manufacturer} {description.Label}: {description.Description}");
        }

        output.WriteLine($"Nodes ({controller.Nodes.Count}):");
        foreach (var node in controller.Nodes.Values.OrderBy(node => node.Id))
        {
            output.WriteLine($"  Node {node.Id}: {ProbeFormatter.DescribeProtocolInfo(node.ProtocolInfo)}, status {node.Status}, interview stage {node.InterviewStage}");
        }

        if (options.InterviewNodeIds.Count == 0)
        {
            output.WriteLine("Listening only: no frame is sent to any device.");
            return;
        }

        output.WriteLine($"Interviewing node(s) {string.Join(", ", options.InterviewNodeIds.Order())}; the wake-up destination is not changed.");
        output.WriteLine(hasNodeCache ? $"Node cache directory: {options.CacheDirectory}" : "Node cache: none.");
    }

    private static void WriteSummary(TextWriter output, ZWaveController controller, IReadOnlyList<SentFrame> frames)
    {
        foreach (var node in controller.Nodes.Values.Where(node => node.Id != controller.OwnNodeId && node.InterviewStage > ZWaveInterviewStage.ProtocolInfo).OrderBy(node => node.Id))
        {
            WriteNodeDetails(output, node);
        }

        output.WriteLine($"Frames sent to devices: {frames.Count}");
        foreach (var group in frames.GroupBy(frame => frame))
        {
            output.WriteLine($"  node {group.Key.NodeId}: {group.Key.Description} x{group.Count()}");
        }
    }

    private static void WriteNodeDetails(TextWriter output, ZWaveNode node)
    {
        output.WriteLine($"Node {node.Id}: interview stage {node.InterviewStage}, status {node.Status}");
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  Identity: manufacturer {FormatId(node.ManufacturerId)}, product type {FormatId(node.ProductType)}, product {FormatId(node.ProductId)}, firmware {node.FirmwareVersion?.ToString() ?? "unknown"}"));
        output.WriteLine(node.DeviceDescription is { } description
            ? $"  Device database: {description.Manufacturer} {description.Label}: {description.Description} (firmware {description.FirmwareMin} to {description.FirmwareMax})"
            : "  Device database: not found");
        foreach (var endpoint in node.Endpoints)
        {
            output.WriteLine($"  Endpoint {endpoint.Index}: generic 0x{endpoint.GenericDeviceClass:X2}, specific 0x{endpoint.SpecificDeviceClass:X2}");
            output.WriteLine($"    Supported: {ProbeFormatter.DescribeCommandClasses(endpoint.SupportedCommandClasses)}");
            output.WriteLine($"    Controlled: {ProbeFormatter.DescribeCommandClasses(endpoint.ControlledCommandClasses)}");
            foreach (var report in endpoint.CapabilityReports)
            {
                output.WriteLine($"    Capability: {ProbeFormatter.DescribeCommandWithFields(report)}");
            }
        }
    }

    private static string FormatId(ushort? id) => id is { } value ? $"0x{value:X4}" : "unknown";
}
