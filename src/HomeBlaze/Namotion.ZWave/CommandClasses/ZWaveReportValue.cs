namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// A value of an <see cref="IZWaveValueReport"/>.
/// </summary>
public readonly record struct ZWaveReportValue
{
    /// <summary>Gets the stable name of the field, the property of the report record, such as "SetpointType".</summary>
    public required string Id { get; init; }

    /// <summary>Gets the label of the field in zwave.xml, such as "Setpoint Type".</summary>
    public required string Label { get; init; }

    /// <summary>Gets the number: an integer, 1 or 0 for a flag, or a decimal; null when the report lacks the field or a decimal's block is shorter than its size or not 1 to 4 bytes.</summary>
    public decimal? Number { get; init; }

    /// <summary>Gets the label of a named value in zwave.xml, such as "Heating 1"; null for a number without a name.</summary>
    public string? Text { get; init; }

    /// <summary>Gets the stable name of a named value, the member of its enum, such as "Heating1"; null exactly when <see cref="Text"/> is null, such as for a placeholder or unknown value.</summary>
    public string? TextId { get; init; }

    /// <summary>Gets the unit of a decimal from its scale, such as "°C"; null when the scale has no known unit or the value is not a decimal.</summary>
    public string? Unit { get; init; }

    /// <summary>Gets whether the value identifies the instance that the other values of the report belong to, such as the setpoint type.</summary>
    public bool IsKey { get; init; }

    /// <summary>Gets the scale of a decimal, which tells it apart from the same value in another scale; null for other values.</summary>
    public int? Scale { get; init; }
}
