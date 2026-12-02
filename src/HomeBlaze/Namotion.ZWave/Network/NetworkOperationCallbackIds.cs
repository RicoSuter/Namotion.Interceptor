namespace Namotion.ZWave.Network;

/// <summary>
/// The callback IDs of the operations of this process, 1 to 255: the first one is random, and each one differs from the one
/// before it, also in the next connection. A late callback of an older operation is therefore unlikely to match, but the
/// node list still decides every outcome. Thread-safe.
/// </summary>
internal static class NetworkOperationCallbackIds
{
    private const int Count = 255;

    private static int _last = Random.Shared.Next(Count);

    public static byte Next() => (byte)((uint)Interlocked.Increment(ref _last) % Count + 1);
}
