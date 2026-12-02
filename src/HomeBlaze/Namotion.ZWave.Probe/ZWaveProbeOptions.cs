using System.Collections.Frozen;

namespace Namotion.ZWave.Probe;

/// <summary>
/// What the probe does on the controller at <paramref name="Port"/>. Without <see cref="InterviewNodeIds"/> it sends no
/// frame to any device.
/// </summary>
/// <param name="Port">The serial port of the controller.</param>
internal sealed record ZWaveProbeOptions(string Port)
{
    /// <summary>
    /// The nodes to interview, the only nodes frames are sent to, and only Gets, No Operation and RequestNodeInfo. Default: none.
    /// </summary>
    public IReadOnlySet<byte> InterviewNodeIds { get; init; } = FrozenSet<byte>.Empty;

    /// <summary>
    /// The directory of the node cache, used only with <see cref="InterviewNodeIds"/>; null for no cache. Its file names
    /// hold the home ID. Default: null.
    /// </summary>
    public string? CacheDirectory { get; init; }

    /// <summary>How long the probe listens after the connect, also while it interviews. Default: 60 s.</summary>
    public TimeSpan ListenTime { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>The time provider of the listen time and the controller's timeouts.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}
