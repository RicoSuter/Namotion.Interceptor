namespace Namotion.Devices.Matter;

/// <summary>
/// The border router could not be reached or gave an unexpected answer. The message is shown to the user and never
/// contains anything the border router sent, which could be the network's keys; for the same reason there is no inner
/// exception.
/// </summary>
internal sealed class ThreadBorderRouterException(string message) : HttpRequestException(message);
