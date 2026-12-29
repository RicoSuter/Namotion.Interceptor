namespace Namotion.Devices.UniFi.Client.Internal;

/// <summary>
/// The result of one internal API request in a poll: the items, or why the request failed.
/// </summary>
internal readonly record struct UniFiInternalRead<T>(T?[]? Items, Exception? Failure)
    where T : class;
