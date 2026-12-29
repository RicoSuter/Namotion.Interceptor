using System.Collections.Frozen;
using System.Globalization;

namespace Namotion.ZWave.Tests.Hardware;

/// <summary>
/// A fact that runs only when <see cref="ZWaveHardwareFactAttribute.PortVariable"/> names the serial port of a real Z-Wave
/// controller and <see cref="NodesVariable"/> lists the nodes the test may send frames to.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class ZWaveHardwareInterviewFactAttribute : FactAttribute
{
    public const string NodesVariable = "ZWAVE_INTERVIEW_NODES";

    public ZWaveHardwareInterviewFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ZWaveHardwareFactAttribute.PortVariable))
            || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(NodesVariable)))
        {
            Skip = $"Sends frames to real Z-Wave devices: Gets, No Operation and RequestNodeInfo. Set {ZWaveHardwareFactAttribute.PortVariable} to the controller's serial port and {NodesVariable} to the comma-separated node IDs that may receive them to run it.";
        }
    }

    /// <summary>The node IDs of <see cref="NodesVariable"/>.</summary>
    public static IReadOnlySet<byte> GetNodeIds() =>
        Environment.GetEnvironmentVariable(NodesVariable)!
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(nodeId => byte.Parse(nodeId, CultureInfo.InvariantCulture))
            .ToFrozenSet();
}
