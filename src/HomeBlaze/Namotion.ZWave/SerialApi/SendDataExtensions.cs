using Namotion.ZWave.Diagnostics;

namespace Namotion.ZWave.SerialApi;

/// <summary>
/// SendData on top of the driver's callback requests.
/// </summary>
internal static class SendDataExtensions
{
    /// <summary>
    /// Sends a command to a node with SendData and returns its transmit status. A status other than OK is a result, not
    /// an exception, so the caller decides about retries and the node's status.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The command does not fit into a SendData frame.</exception>
    /// <exception cref="ZWaveTimeoutException">The ACK, the response or the callback did not arrive in time; the connection stays up.</exception>
    public static Task<SendDataResult> SendDataAsync(
        this SerialApiDriver driver, byte nodeId, ReadOnlyMemory<byte> command, byte transmitOptions, CancellationToken cancellationToken) =>
        driver.SendDataAsync(nodeId, command, transmitOptions, immediate: false, cancellationToken);

    /// <summary>
    /// Sends a command to a node with SendData and returns its transmit status, like
    /// <see cref="SendDataAsync(SerialApiDriver, byte, ReadOnlyMemory{byte}, byte, CancellationToken)"/>; an
    /// <paramref name="immediate"/> command is written before the queued ones that are not, after the transaction in flight.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The command does not fit into a SendData frame.</exception>
    /// <exception cref="ZWaveTimeoutException">The ACK, the response or the callback did not arrive in time; the connection stays up.</exception>
    public static async Task<SendDataResult> SendDataAsync(
        this SerialApiDriver driver, byte nodeId, ReadOnlyMemory<byte> command, byte transmitOptions, bool immediate, CancellationToken cancellationToken)
    {
        var payload = new byte[command.Length + 3];
        payload[0] = nodeId;
        payload[1] = (byte)command.Length;
        command.Span.CopyTo(payload.AsSpan(2));
        payload[^1] = transmitOptions;

        var callback = await driver.SendCallbackRequestAsync(FunctionId.SendData, payload, SerialApiCallback.SendData, immediate, cancellationToken).ConfigureAwait(false);
        if (callback is not { } frame)
        {
            return SendDataResult.NotAccepted;
        }

        return new SendDataResult(
            true,
            (ZWaveTransmitStatus)frame.Payload[1],
            LinkDiagnosticsFrames.TryParseTransmitReport(frame.Payload, out var report) ? report : null);
    }
}
