using HueApi;
using HueApi.Models.Exceptions;

namespace Namotion.Devices.Philips.Hue;

/// <summary>
/// Gets a new app key from a bridge whose Link button was pressed.
/// </summary>
public static class HueBridgePairing
{
    private const string LinkButtonNotPressedMessage =
        "The bridge returned no app key. Press its Link button, then pair again within 30 seconds.";

    private static readonly TimeSpan IdentityTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Registers HomeBlaze with the bridge at <paramref name="hostAddress"/> once the bridge there reports
    /// <paramref name="bridgeId"/>, ignoring case, and returns the new app key.
    /// </summary>
    /// <param name="hostAddress">The IP address or host name of the bridge, optionally with a port.</param>
    /// <param name="bridgeId">The ID the bridge must report.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">The host address is invalid, the bridge there reports another ID, or it
    /// returned no app key, such as when its Link button was not pressed. The message says which.</exception>
    public static async Task<string> PairAsync(string hostAddress, string bridgeId, CancellationToken cancellationToken)
    {
        hostAddress = hostAddress.Trim();
        if (hostAddress.Length == 0 || HueBridgeIdentity.TryCreateBaseAddress(hostAddress) is not { } baseAddress)
        {
            throw new InvalidOperationException(HueBridge.ValidateHostAddress(hostAddress) ?? "Enter the host address of the bridge.");
        }

        using (var timeoutCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeoutCancellation.CancelAfter(IdentityTimeout);
            var reportedBridgeId = await HueBridgeIdentity.ReadBridgeIdAsync(
                HueBridgeIdentity.CreateHandler(), baseAddress, timeoutCancellation.Token);
            if (!string.Equals(reportedBridgeId, bridgeId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"The bridge at {hostAddress} is {reportedBridgeId}, not {bridgeId.Trim()}.");
            }
        }

        try
        {
            var result = await LocalHueApi.RegisterAsync(hostAddress, "HomeBlaze", "Local", true, cancellationToken);
            if (result?.Username is { } appKey)
            {
                return appKey;
            }
        }
        catch (LinkButtonNotPressedException)
        {
            // Reported below with the same message as an answer without a key.
        }

        throw new InvalidOperationException(LinkButtonNotPressedMessage);
    }
}
