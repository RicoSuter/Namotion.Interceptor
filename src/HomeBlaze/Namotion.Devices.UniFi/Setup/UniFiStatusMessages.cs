using Namotion.Devices.UniFi.Client.Errors;

namespace Namotion.Devices.UniFi.Setup;

/// <summary>
/// The status messages of a console and a connection check. None contains the API key.
/// </summary>
internal static class UniFiStatusMessages
{
    internal const string NoHostAddress = "No host address configured";
    internal const string NoApiKey = "No API key configured.";
    internal const string ApiKeyRejected = "API key rejected. Check the key and that its admin still exists.";

    /// <returns>The text a status message shows for a failure.</returns>
    internal static string Describe(Exception exception) => exception switch
    {
        UniFiAuthenticationException => ApiKeyRejected,
        UniFiPermissionException permission => $"The API key cannot read {permission.Endpoint}.",
        UniFiResponseException { StatusCode: null } response =>
            $"The console returned data HomeBlaze cannot read for {response.Endpoint}: {response.Detail ?? response.InnerException?.GetBaseException().Message ?? "the response was empty"}",
        _ => exception.Message
    };
}
