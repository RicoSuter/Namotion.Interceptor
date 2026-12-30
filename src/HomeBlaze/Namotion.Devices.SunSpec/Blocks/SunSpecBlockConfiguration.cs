using System.Text.RegularExpressions;
using HomeBlaze.Abstractions.Attributes;

namespace Namotion.Devices.SunSpec.Blocks;

/// <summary>
/// A vendor block to read: which definition, at which address, of which unit.
/// </summary>
/// <remarks>
/// Every member carries <see cref="ConfigurationAttribute"/>: the configuration serializer writes only the members of a
/// nested value that have it.
/// </remarks>
public sealed partial record SunSpecBlockConfiguration
{
    /// <summary>
    /// Gets whether <paramref name="name"/> is a valid block name: a letter followed by letters, digits or underscores.
    /// </summary>
    public static bool IsValidName(string? name) => name is not null && NamePattern().IsMatch(name);

    /// <summary>Gets the name, unique across the device and the key of the block in its unit; a letter followed by letters, digits or underscores.</summary>
    [Configuration]
    public required string Name { get; init; }

    /// <summary>Gets the name of the block definition, such as <c>solaredge_battery</c>.</summary>
    [Configuration]
    public required string Definition { get; init; }

    /// <summary>Gets the address of the block's first register, 0 to 65535.</summary>
    [Configuration]
    public required int Address { get; init; }

    /// <summary>Gets the unit ID, one of the configured unit IDs; <c>null</c> means the first configured unit ID.</summary>
    [Configuration]
    public int? UnitId { get; init; }

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*\z")]
    private static partial Regex NamePattern();
}
