namespace Namotion.ZWave.Generator.Model;

/// <summary>
/// A command class in its latest version, with every command merged across its versions.
/// </summary>
internal sealed record CommandClassModel(byte Id, string XmlName, string Help, byte LatestVersion, IReadOnlyList<CommandModel> Commands)
{
    /// <summary>Gets whether overrides.json allows the reports of the command class to carry values.</summary>
    public bool HasValueReports { get; init; } = true;
}

/// <summary>
/// A command with the layout of the latest version, or with an <see cref="OpaqueReason"/> and no parameters when the layout cannot be modeled.
/// </summary>
internal sealed record CommandModel(byte Id, string XmlName, string Help, byte MinimumVersion, IReadOnlyList<ParameterModel> Parameters, string? OpaqueReason)
{
    public bool IsOpaque => OpaqueReason is not null;

    /// <summary>
    /// Gets the bits of the command byte that hold the command ID (cmd_mask); the other bits carry data. 0xFF for most commands.
    /// </summary>
    public byte CommandMask { get; init; } = byte.MaxValue;

    /// <summary>Gets the zwave.xml labels of the values that overrides.json makes the keys of the report, or null when its Get decides them.</summary>
    public IReadOnlyList<string>? ValueReportKeys { get; init; }

    /// <summary>Gets whether overrides.json denies the report values although its command class has them.</summary>
    public bool IsValueReportExcluded { get; init; }
}

/// <summary>
/// A parameter. <see cref="Key"/> identifies it within its command or group; sizes and conditions reference parameters by key.
/// </summary>
internal abstract record ParameterModel(int Key, string XmlName)
{
    /// <summary>Gets the first command class version whose command has this parameter.</summary>
    public byte MinimumVersion { get; init; } = 1;

    /// <summary>Gets the condition under which the parameter is present, or null when its version alone decides.</summary>
    public PresenceCondition? Condition { get; init; }

    /// <summary>Gets what the parameter references (encaptype in zwave.xml).</summary>
    public ParameterReference Reference { get; init; }
}

/// <summary>What a parameter references, from its encaptype.</summary>
internal enum ParameterReference
{
    None,

    /// <summary>A command class ID, or a list of them (CMD_CLASS_REF).</summary>
    CommandClass,

    /// <summary>A command ID (CMD_REF).</summary>
    Command,

    /// <summary>The payload of an encapsulated command (CMD_DATA).</summary>
    CommandData,

    /// <summary>A whole encapsulated command with its command class and command IDs (CMD_ENCAP).</summary>
    EncapsulatedCommand
}

/// <summary>An unsigned big-endian integer of <see cref="Width"/> bytes, with named values for a CONST parameter.</summary>
internal sealed record IntegerParameter(int Key, string XmlName, int Width, IReadOnlyList<NamedValue> Values) : ParameterModel(Key, XmlName)
{
    /// <summary>Gets whether the parameter is a command class ID, generated as ZWaveCommandClassId.</summary>
    public bool IsCommandClassReference => Width == 1 && Values.Count == 0 && Reference == ParameterReference.CommandClass;
}

/// <summary>One byte split into fields.</summary>
internal sealed record StructByteParameter(int Key, string XmlName, IReadOnlyList<FieldModel> Fields) : ParameterModel(Key, XmlName);

/// <summary>Bytes whose length <see cref="Size"/> gives.</summary>
internal sealed record BytesParameter(int Key, string XmlName, SizeSource Size) : ParameterModel(Key, XmlName);

/// <summary>A group of parameters repeated <see cref="Count"/> times.</summary>
internal sealed record GroupParameter(int Key, string XmlName, SizeSource Count, IReadOnlyList<ParameterModel> Parameters) : ParameterModel(Key, XmlName);

internal enum FieldKind
{
    Bits,
    Flag,
    Enum
}

/// <summary>A field of a STRUCT_BYTE: value = (byte &amp; Mask) &gt;&gt; Shift, with the mask of the latest version.</summary>
internal sealed record FieldModel(string XmlName, FieldKind Kind, byte Mask, int Shift, IReadOnlyList<string> EnumValues)
{
    /// <summary>Gets the first command class version whose parameter has this field.</summary>
    public byte MinimumVersion { get; init; } = 1;

    /// <summary>
    /// Gets the reserved values of an enum field that zwave.xml skips before a value with a key, such as 0 before
    /// Humidifier 1; empty for the other fields.
    /// </summary>
    public IReadOnlyList<byte> EnumGaps { get; init; } = [];

    /// <summary>
    /// Gets the masks of the field from <see cref="MinimumVersion"/> on, each from its version until the next entry, the
    /// last one being <see cref="Mask"/>: a single entry when the mask never changed. Empty only for a reserved field.
    /// </summary>
    public IReadOnlyList<FieldVersionMask> VersionMasks { get; init; } = [];
}

/// <summary>The mask of a field from <see cref="Version"/> on.</summary>
internal sealed record FieldVersionMask(byte Version, byte Mask);

internal sealed record NamedValue(string Name, byte Value);

internal abstract record SizeSource;

/// <summary>A fixed number of bytes.</summary>
internal sealed record FixedSize(int Length) : SizeSource;

/// <summary>The rest of the payload plus <see cref="Change"/> (zero or negative: the bytes of the parameters after it).</summary>
internal sealed record RestSize(int Change) : SizeSource;

/// <summary>((value of parameter <see cref="ParameterKey"/>) &amp; Mask) &gt;&gt; Shift, plus <see cref="Change"/>.</summary>
internal sealed record ReferencedSize(int ParameterKey, byte Mask, int Shift, int Change) : SizeSource;

/// <summary>Present when (value of parameter <see cref="ParameterKey"/>) &amp; Mask is not 0; for an integer wider than a byte, Mask is 0xFF and means the whole value.</summary>
internal sealed record PresenceCondition(int ParameterKey, byte Mask);
