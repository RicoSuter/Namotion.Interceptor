namespace Namotion.Devices.Nut.Protocol;

/// <summary>
/// One line of a <c>LIST UPS</c> reply: the name the server knows the UPS by and its description.
/// </summary>
internal readonly record struct NutUpsEntry(string Name, string Description);
