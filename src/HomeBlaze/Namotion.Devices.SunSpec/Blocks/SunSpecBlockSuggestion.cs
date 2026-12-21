namespace Namotion.Devices.SunSpec.Blocks;

/// <summary>
/// A known block that fits the device and is not configured yet. Suggesting it reads nothing.
/// </summary>
public sealed record SunSpecBlockSuggestion(string Name, string Definition, int Address, int UnitId);
