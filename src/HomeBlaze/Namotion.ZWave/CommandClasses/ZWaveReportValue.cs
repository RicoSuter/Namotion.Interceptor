namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// A value of an <see cref="IZWaveValueReport"/>.
/// </summary>
/// <param name="Name">The label of the field in zwave.xml, such as "Setpoint Type".</param>
/// <param name="Number">The number: an integer, 1 or 0 for a flag, or a decimal; null when the report lacks the field or a decimal's size is not 1 to 4 bytes.</param>
/// <param name="Text">The label of a named value, such as "Heating 1"; null for a number without a name.</param>
/// <param name="Unit">The unit of a decimal from its scale, such as "°C"; null when the scale has no known unit or the value is not a decimal.</param>
/// <param name="IsKey">Whether the value identifies the instance that the other values of the report belong to, such as the setpoint type.</param>
/// <param name="Scale">The scale of a decimal without a known unit, which tells it apart from the same value in another scale; null otherwise.</param>
public readonly record struct ZWaveReportValue(string Name, decimal? Number, string? Text, string? Unit, bool IsKey, int? Scale);
