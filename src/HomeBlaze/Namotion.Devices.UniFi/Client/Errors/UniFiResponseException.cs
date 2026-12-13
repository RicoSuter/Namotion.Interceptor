namespace Namotion.Devices.UniFi.Client.Errors;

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
