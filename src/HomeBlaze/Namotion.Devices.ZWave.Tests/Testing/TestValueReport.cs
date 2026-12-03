using System.Buffers;
using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>A value report of any command class, command, id, label and values, for the mapping of generic values.</summary>
internal sealed class TestValueReport(ZWaveCommandClassId commandClass, byte command, string id, string label, params ZWaveReportValue[] values) : IZWaveValueReport
{
    public ZWaveCommandClassId CommandClass => commandClass;

    public byte Command => command;

    public string Id => id;

    public string Label => label;

    public ImmutableArray<ZWaveReportValue> GetValues() => [.. values];

    public void EncodePayload(IBufferWriter<byte> buffer, byte version) => throw new NotSupportedException();
}
