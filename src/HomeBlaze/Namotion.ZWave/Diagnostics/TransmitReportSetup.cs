using Microsoft.Extensions.Logging;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Diagnostics;

/// <summary>Enables the transmit report of the SendData callback with SerialApiSetup, when the stick lists the function.</summary>
internal static class TransmitReportSetup
{
    /// <summary>
    /// Asks the stick for its supported setup commands and enables the transmit report when it lists it, with at most two
    /// short diagnostic requests. Returns false, with one Information log, when the stick does not list SerialApiSetup, does
    /// not support or refuses the report, answers something else or does not answer in time.
    /// </summary>
    /// <exception cref="ZWaveConnectionException">The connection failed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<bool> TryEnableAsync(SerialApiDriver driver, SerialApiCapabilities capabilities, ILogger logger, CancellationToken cancellationToken)
    {
        if (!capabilities.Supports(FunctionId.SerialApiSetup))
        {
            logger.TryLog(LogLevel.Information, null, "The Z-Wave controller does not list SerialApiSetup, so there are no transmit reports and no signal strength.");
            return false;
        }

        try
        {
            var supported = await driver.SendDiagnosticRequestAsync(FunctionId.SerialApiSetup, LinkDiagnosticsFrames.GetSupportedSetupCommandsRequest, cancellationToken).ConfigureAwait(false);
            if (!LinkDiagnosticsFrames.TryParseSupportsTransmitReport(supported.Payload, out var isSupported))
            {
                logger.TryLog(LogLevel.Information, null, "The Z-Wave controller answered the request for its setup commands with something unexpected, so transmit reports are not enabled.");
                return false;
            }

            if (!isSupported)
            {
                logger.TryLog(LogLevel.Information, null, "The Z-Wave controller does not support transmit reports.");
                return false;
            }

            var enabled = await driver.SendDiagnosticRequestAsync(FunctionId.SerialApiSetup, LinkDiagnosticsFrames.EnableTransmitReportRequest, cancellationToken).ConfigureAwait(false);
            if (!LinkDiagnosticsFrames.IsTransmitReportEnabled(enabled.Payload))
            {
                logger.TryLog(LogLevel.Information, null, "The Z-Wave controller did not enable transmit reports.");
                return false;
            }

            logger.TryLog(LogLevel.Debug, null, "The Z-Wave controller enabled transmit reports.");
            return true;
        }
        catch (Exception exception) when (exception is ZWaveTimeoutException or ZWaveControllerException)
        {
            logger.TryLog(LogLevel.Information, exception, "The Z-Wave controller did not answer the setup of transmit reports in time or refused it, so they are not enabled.");
            return false;
        }
    }
}
