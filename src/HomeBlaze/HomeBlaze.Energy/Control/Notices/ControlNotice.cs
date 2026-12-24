namespace HomeBlaze.Energy.Control.Notices;

/// <summary>
/// Something that an owner should know about the control of an energy manager or of one of its loads.
/// </summary>
/// <param name="Kind">What a page does with it.</param>
/// <param name="Text">What it says, in sentences for the owner.</param>
/// <param name="Details">The technical part, or null.</param>
public sealed record ControlNotice(ControlNoticeKind Kind, string Text, string? Details = null)
{
    /// <summary>
    /// The key of a device that cannot be found and was left as it was, for <see cref="LeftDevices.Forget(EnergyManager, string)"/>, or null.
    /// </summary>
    public string? DeviceKey { get; init; }
}
