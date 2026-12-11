using System.Net;
using System.Text.Json;
using Microsoft.Kiota.Abstractions;
using Namotion.Devices.Networking;
using Namotion.Devices.UniFi.Client.Errors;
using Namotion.Devices.UniFi.Client.Generated.Models;

namespace Namotion.Devices.UniFi.Client;

internal static class UniFiFailureTranslator
{
    /// <returns>The exception to throw instead, or null to let the exception propagate as is.</returns>
    internal static UniFiException? Translate(Exception exception, string endpoint, CertificateInfo? rejectedCertificate)
    {
        switch (exception)
        {
            case UniFiException:
                return null;

            case HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } when rejectedCertificate is not null:
                return new UniFiCertificateException(rejectedCertificate.Pin, rejectedCertificate.Fingerprint, exception);

            case ApiException { ResponseStatusCode: (int)HttpStatusCode.Unauthorized }:
                return new UniFiAuthenticationException(exception);

            case ApiException { ResponseStatusCode: (int)HttpStatusCode.Forbidden }:
                return new UniFiPermissionException(endpoint, exception);

            case Error20Message error:
                return new UniFiResponseException(endpoint, error.ResponseStatusCode, error.Code, exception, error.MessageEscaped);

            case ApiException { InnerException: JsonException }:
                return new UniFiResponseException(endpoint, null, null, exception);

            case ApiException apiException:
                return new UniFiResponseException(endpoint, apiException.ResponseStatusCode, null, exception);

            case JsonException or InvalidOperationException when exception is not ReadOnlyViolationException:
                return new UniFiResponseException(endpoint, null, null, exception);

            default:
                return null;
        }
    }
}
