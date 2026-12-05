namespace Namotion.ZWave.DeviceDatabase;

/// <summary>
/// A comment of the device database about a device, such as a known firmware bug.
/// </summary>
/// <param name="Level">The severity.</param>
/// <param name="Text">The text, possibly with Markdown.</param>
public sealed record ZWaveDeviceComment(ZWaveDeviceCommentLevel Level, string Text);
