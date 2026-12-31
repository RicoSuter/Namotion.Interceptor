namespace Namotion.Devices.Matter.ThreadNetwork;

/// <summary>
/// The border router could not be reached or gave an unexpected answer. The message is shown to the user and never
/// contains anything the border router sent, which could be the network's keys, except a state that is a short lower-case
/// word; for the same reason there is no inner exception.
/// </summary>
// Not a direct subclass of Exception, which Sonar S3871 would require to be public; no one outside should catch it.
internal sealed class ThreadBorderRouterException(string message) : HttpRequestException(message);
