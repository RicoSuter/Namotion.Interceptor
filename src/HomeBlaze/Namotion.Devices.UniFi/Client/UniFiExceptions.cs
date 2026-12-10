namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// A request to the console failed in a way the console answered or the response could not be read. Never carries the API key.
/// </summary>
public abstract class UniFiException : Exception
{
    private protected UniFiException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The console rejected the API key (401).
/// </summary>
public sealed class UniFiAuthenticationException : UniFiException
{
    internal UniFiAuthenticationException(Exception? innerException = null)
        : base("The UniFi console rejected the API key. Check that the key exists and has not been revoked.", innerException)
    {
    }
}

/// <summary>
/// The API key is not allowed to read an endpoint (403).
/// </summary>
public sealed class UniFiPermissionException : UniFiException
{
    internal UniFiPermissionException(string endpoint, Exception? innerException = null)
        : base($"The API key is not allowed to read '{endpoint}' on the UniFi console.", innerException)
    {
        Endpoint = endpoint;
    }

    public string Endpoint { get; }
}

/// <summary>
/// The console presented a key other than the trusted one.
/// </summary>
public sealed class UniFiCertificateException : UniFiException
{
    internal UniFiCertificateException(string presentedPublicKeyPin, string fingerprint, Exception? innerException = null)
        : base("The UniFi console presented a certificate other than the trusted one. Check it and trust the new key by setting PublicKeyPin.", innerException)
    {
        PresentedPublicKeyPin = presentedPublicKeyPin;
        Fingerprint = fingerprint;
    }

    public string PresentedPublicKeyPin { get; }

    public string Fingerprint { get; }
}

/// <summary>
/// The console answered with another failure status or a body that could not be parsed.
/// </summary>
public sealed class UniFiResponseException : UniFiException
{
    internal UniFiResponseException(string endpoint, int? statusCode, string? code, Exception? innerException = null, string? detail = null)
        : base(CreateMessage(endpoint, statusCode, code, detail), innerException)
    {
        Endpoint = endpoint;
        StatusCode = statusCode;
        Code = code;
        Detail = string.IsNullOrEmpty(detail) ? null : detail;
    }

    public string Endpoint { get; }

    /// <summary>The HTTP status code, or null when the body could not be parsed.</summary>
    public int? StatusCode { get; }

    /// <summary>The error code of the console's error body, or null when it sent none.</summary>
    public string? Code { get; }

    /// <summary>The message of the console's error body, or why the response could not be read; null when neither is known.</summary>
    public string? Detail { get; }

    private static string CreateMessage(string endpoint, int? statusCode, string? code, string? detail)
    {
        var suffix = string.IsNullOrEmpty(detail) ? string.Empty : $" {detail}";
        if (statusCode is null)
        {
            return $"The UniFi console answered '{endpoint}' with a response that could not be read.{suffix}";
        }

        var codeSuffix = code is null ? string.Empty : $" ({code})";
        return $"The UniFi console answered '{endpoint}' with status {statusCode}{codeSuffix}.{suffix}";
    }
}
