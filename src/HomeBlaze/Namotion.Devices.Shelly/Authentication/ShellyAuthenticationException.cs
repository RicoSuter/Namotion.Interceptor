using System.Net;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// A request that the device did not execute, because it requires, rejects or limits authentication. The message never
/// contains the password or a value derived from it.
/// </summary>
internal sealed class ShellyAuthenticationException(string message, HttpStatusCode statusCode)
    : HttpRequestException(message, null, statusCode)
{
    internal const string PasswordRequiredMessage =
        "The device requires a password. Set its password in the configuration.";

    internal const string PasswordRejectedMessage =
        "The device rejected the password. Check the password in the configuration; until it changes, it is tried again only after a pause.";

    internal const string ThrottledMessage =
        "The device limits authentication at the moment (429 Too Many Requests) and is asked again after a pause.";

    internal const string StaleMessage =
        "The device let the authentication challenge expire before it was answered.";

    internal const string UnsupportedChallengeMessage =
        "The device asks for an authentication method that this integration does not support, so the password was not used.";

    internal const string RedirectedMessage =
        "The device redirected the request to another address, which is not given the authentication.";
}
