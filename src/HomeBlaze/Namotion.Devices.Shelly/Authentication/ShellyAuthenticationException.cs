using System.Net;

namespace Namotion.Devices.Shelly.Authentication;

/// <summary>
/// A request that the device did not execute, because of its authentication or a redirect. The message never contains
/// the password or a value derived from it.
/// </summary>
internal sealed class ShellyAuthenticationException(string message, HttpStatusCode statusCode = HttpStatusCode.Unauthorized)
    : HttpRequestException(message, null, statusCode)
{
    internal const string PasswordRequiredMessage =
        "The device requires a password. Set its password in the configuration.";

    internal const string PasswordNotRequiredMessage =
        "A password is set, but authentication is disabled on the device. Enable it on the device, or remove the password.";

    internal const string PasswordRejectedMessage =
        "The device rejected the password. Check the password in the configuration; until it changes, it is tried again only after a pause.";

    internal const string ThrottledMessage =
        "The device limits requests at the moment (429 Too Many Requests) and is polled again after a pause.";

    internal const string StaleMessage =
        "The device let the authentication challenge expire before it was answered.";

    internal const string UnsupportedChallengeMessage =
        "The device asks for an authentication method that this integration does not support, so the password was not used.";

    internal const string UnsupportedFirmwareMessage =
        "The password can only be used with firmware 1.0.2 or later. Update the firmware of the device.";

    internal const string RedirectedMessage =
        "The device redirected the request to another address, which is not followed when a password is set.";

    internal const string SupersededMessage =
        "The command was not executed, because a newer command was sent before it reached the device.";

    /// <summary>Gets a value indicating whether the device only limits requests, so the password was not rejected.</summary>
    public bool IsThrottled => StatusCode == HttpStatusCode.TooManyRequests;
}
