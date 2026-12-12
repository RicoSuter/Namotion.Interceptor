namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// The outcome of searching a unit for the "SunS" marker: the chain, or why none was read.
/// </summary>
/// <param name="Chain">The chain, or <c>null</c> when no marker was found.</param>
/// <param name="AddressWithoutMarker">
/// The address that ended the search without the marker (all-zero or all-0xFFFF registers, or a reply that does not
/// fit), or <c>null</c> when a chain was read or every marker address was read without finding it.
/// </param>
/// <param name="IsEveryReadRejected">Whether the device rejected the marker read at every marker address.</param>
/// <param name="ReplyError">Why the reply at <paramref name="AddressWithoutMarker"/> does not fit, or <c>null</c> when it fits.</param>
internal readonly record struct SunSpecMarkerSearchResult(
    SunSpecChain? Chain, int? AddressWithoutMarker, bool IsEveryReadRejected, InvalidDataException? ReplyError = null)
{
    private static readonly string NoMarkerCause =
        $"no \"SunS\" marker at {string.Join(", ", SunSpecChainReader.MarkerAddresses[..^1])} or {SunSpecChainReader.MarkerAddresses[^1]}";

    private static readonly string AllRejectedCause = $"{NoMarkerCause} (all reads rejected)";

    /// <summary>
    /// Gets why no chain was read, for the log and the status, such as <c>no "SunS" marker at 40000</c> or
    /// <c>a reply that does not fit at 40000</c>.
    /// </summary>
    public string MissingCause => (AddressWithoutMarker, ReplyError, IsEveryReadRejected) switch
    {
        ({ } address, not null, _) => $"a reply that does not fit at {address}",
        ({ } address, null, _) => $"no \"SunS\" marker at {address}",
        (null, _, true) => AllRejectedCause,
        _ => NoMarkerCause
    };
}
