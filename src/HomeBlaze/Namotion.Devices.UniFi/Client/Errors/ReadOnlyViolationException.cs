namespace Namotion.Devices.UniFi.Client.Errors;

/// <summary>
/// A request other than GET, or one for a blocked endpoint, was attempted: a programming error, not a failure of the console.
/// </summary>
internal sealed class ReadOnlyViolationException(string message) : InvalidOperationException(message);
