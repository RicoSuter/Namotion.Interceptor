namespace Namotion.ZWave.SerialApi;

/// <summary>Reads the protocol info of a node with GetNodeProtocolInfo, which the controller answers from its memory.</summary>
internal static class ProtocolInfoReader
{
    /// <summary>Returns the protocol info, or null when the controller has no such node (generic device class 0).</summary>
    /// <exception cref="ZWaveException">The response was invalid, or the request failed.</exception>
    /// <exception cref="ObjectDisposedException">The driver was disposed.</exception>
    /// <exception cref="OperationCanceledException">The <paramref name="cancellationToken"/> was canceled.</exception>
    public static async Task<ZWaveProtocolInfo?> ReadAsync(SerialApiDriver driver, byte nodeId, CancellationToken cancellationToken)
    {
        var response = await driver.SendRequestAsync(FunctionId.GetNodeProtocolInfo, new[] { nodeId }, cancellationToken).ConfigureAwait(false);
        if (ApplicationFrames.TryParseProtocolInfo(response.Payload, out var protocolInfo))
        {
            return protocolInfo;
        }

        return response.Payload.Length >= 5 && response.Payload[4] == 0
            ? null
            : throw new ZWaveException($"The Z-Wave controller sent an invalid response to GetNodeProtocolInfo for node {nodeId}.");
    }
}
