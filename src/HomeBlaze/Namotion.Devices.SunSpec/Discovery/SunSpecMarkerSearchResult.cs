namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// The outcome of searching a unit for the "SunS" marker: the chain, or why none was read.
/// </summary>
/// <param name="Chain">The chain, or <c>null</c> when no marker was found.</param>
/// <param name="AddressWithoutMarker">
/// The address that ended the search without the marker (all-zero registers or the wrong register count), or <c>null</c>
/// when a chain was read or every marker address was read without finding it.
/// </param>
/// <param name="IsEveryReadRejected">Whether the device rejected the marker read at every marker address.</param>
internal readonly record struct SunSpecMarkerSearchResult(SunSpecChain? Chain, int? AddressWithoutMarker, bool IsEveryReadRejected)
{
    private static readonly string NoMarkerCause =
        $"no \"SunS\" marker at {string.Join(", ", SunSpecChainReader.MarkerAddresses[..^1])} or {SunSpecChainReader.MarkerAddresses[^1]}";

    private static readonly string AllRejectedCause = $"{NoMarkerCause} (all reads rejected)";

    /// <summary>
    /// Gets why no chain was read, for the log and the status, such as <c>no "SunS" marker at 40000</c>.
    /// </summary>
    public string MissingCause => (AddressWithoutMarker, IsEveryReadRejected) switch
    {
        ({ } address, _) => $"no \"SunS\" marker at {address}",
        (null, true) => AllRejectedCause,
        _ => NoMarkerCause
    };
}
