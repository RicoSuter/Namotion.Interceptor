namespace Namotion.Devices.Nut.Protocol;

/// <summary>
/// The server sent something that is not valid NUT protocol: an unexpected or over-long line, a malformed line, or
/// the end of the stream in the middle of a reply.
/// </summary>
#pragma warning disable S3871 // Internal on purpose: only the protocol client and the connection loop of this library use it.
internal sealed class NutProtocolException(string message) : Exception(message);
#pragma warning restore S3871
