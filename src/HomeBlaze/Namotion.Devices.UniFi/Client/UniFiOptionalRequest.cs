using Microsoft.Extensions.Logging;

namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// Tracks whether an optional request fails across the polls of one connection, so that a run of failures is logged
/// once. Used by the polling loop only.
/// </summary>
internal sealed class UniFiOptionalRequest(string endpoint)
{
    private bool _isFailing;

    /// <param name="logger">The logger of the connection.</param>
    /// <param name="failure">Why the request failed in this poll, null when it worked.</param>
    internal void Report(ILogger logger, Exception? failure)
    {
        if (failure is not null)
        {
            if (!_isFailing)
            {
                _isFailing = true;
                logger.LogWarning(failure, "The UniFi internal API request for '{Endpoint}' failed; its values stay empty until it works again.", endpoint);
            }
            else
            {
                logger.LogDebug(failure, "The UniFi internal API request for '{Endpoint}' still fails.", endpoint);
            }
        }
        else if (_isFailing)
        {
            _isFailing = false;
            logger.LogInformation("The UniFi internal API request for '{Endpoint}' works again.", endpoint);
        }
    }
}
