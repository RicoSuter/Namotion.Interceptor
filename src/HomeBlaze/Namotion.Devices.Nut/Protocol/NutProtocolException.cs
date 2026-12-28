namespace Namotion.Devices.Nut.Protocol;

/// <summary>
/// The server sent something that is not valid NUT protocol: an unexpected or over-long line, a malformed line, or
/// the end of the stream in the middle of a reply.
/// </summary>
internal sealed class NutProtocolException(string message) : IOException(message);
