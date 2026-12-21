using System.Collections.Frozen;
using System.Globalization;

namespace Namotion.ZWave.Probe;

/// <summary>The probe's command line.</summary>
internal static class ZWaveProbeArguments
{
    public const string Usage =
        """
        Usage: Namotion.ZWave.Probe --port <path> [--interview <id,id,...>] [--cache <directory>] [--listen <seconds>] [--trace]

          --port <path>          Serial port of the controller, such as /dev/serial/by-id/usb-0658_0200-if00.
          --interview <ids>      Interviews these nodes (1 to 232) with Gets, No Operation and RequestNodeInfo only.
                                 Without it, no frame is sent to any device.
          --cache <directory>    Node cache directory, used only with --interview. Its file names hold the home ID.
          --listen <seconds>     How long to listen for reports after the connect. Default: 60.
          --trace                Logs every byte. The trace holds the home ID: do not share it unedited.
        """;

    private const byte MaximumNodeId = 232;

    // The longest delay Task.Delay accepts.
    private const int MaximumListenSeconds = 4_294_967;

    /// <summary>Parses the arguments, or returns the reason they are invalid.</summary>
    public static bool TryParse(IReadOnlyList<string> arguments, out ZWaveProbeOptions? options, out bool trace, out string? error)
    {
        options = null;
        trace = false;
        var parsed = new ZWaveProbeOptions("");
        var remaining = new Queue<string>(arguments);
        while (remaining.TryDequeue(out var argument))
        {
            if (argument == "--trace")
            {
                trace = true;
            }
            else if (!remaining.TryDequeue(out var value))
            {
                error = argument is "--port" or "--interview" or "--cache" or "--listen" ? $"The option {argument} needs a value." : $"Unknown option '{argument}'.";
                return false;
            }
            else if (!TryApply(argument, value, ref parsed, out error))
            {
                return false;
            }
        }

        if (string.IsNullOrWhiteSpace(parsed.Port))
        {
            error = "The option --port is required.";
            return false;
        }

        options = parsed;
        error = null;
        return true;
    }

    private static bool TryApply(string option, string value, ref ZWaveProbeOptions options, out string? error)
    {
        error = null;
        switch (option)
        {
            case "--port":
                options = options with { Port = value };
                return true;
            case "--cache":
                options = options with { CacheDirectory = value };
                return true;
            case "--interview" when TryParseNodeIds(value, out var nodeIds):
                options = options with { InterviewNodeIds = nodeIds };
                return true;
            case "--interview":
                error = $"Invalid node IDs '{value}': expected comma-separated numbers from 1 to {MaximumNodeId}.";
                return false;
            case "--listen" when TryParseSeconds(value, out var listenTime):
                options = options with { ListenTime = listenTime };
                return true;
            case "--listen":
                error = $"Invalid listen time '{value}': expected a whole number of seconds from 1 to {MaximumListenSeconds}.";
                return false;
            default:
                error = $"Unknown option '{option}'.";
                return false;
        }
    }

    private static bool TryParseSeconds(string value, out TimeSpan time)
    {
        var isValid = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds is > 0 and <= MaximumListenSeconds;
        time = TimeSpan.FromSeconds(seconds);
        return isValid;
    }

    private static bool TryParseNodeIds(string value, out IReadOnlySet<byte> nodeIds)
    {
        var parsed = new HashSet<byte>();
        foreach (var part in value.Split(','))
        {
            if (!byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var nodeId) || nodeId is 0 or > MaximumNodeId)
            {
                nodeIds = FrozenSet<byte>.Empty;
                return false;
            }

            parsed.Add(nodeId);
        }

        nodeIds = parsed.ToFrozenSet();
        return true;
    }
}
