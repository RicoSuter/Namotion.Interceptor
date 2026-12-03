using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Mapping;

/// <summary>The report value that a <see cref="ZWaveValue"/> entry holds: its command class, command and field label.</summary>
internal readonly record struct ZWaveValueOrigin(ZWaveCommandClassId CommandClass, byte Command, string Name);
