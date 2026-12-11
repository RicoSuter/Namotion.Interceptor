namespace Namotion.Devices.SunSpec.Blocks;

/// <summary>
/// A vendor block to read: which definition, at which address, of which unit.
/// </summary>
public sealed record SunSpecBlockConfiguration
{
    /// <summary>Gets the name, the key of the block in its unit; a letter followed by letters, digits or underscores.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the name of the block definition, such as <c>solaredge_battery</c>.</summary>
    public required string Definition { get; init; }

    /// <summary>Gets the address of the block's first register, 0 to 65535.</summary>
    public required int Address { get; init; }

    /// <summary>Gets the unit ID, one of the configured unit IDs; <c>null</c> means the first configured unit ID.</summary>
    public int? UnitId { get; init; }
}
