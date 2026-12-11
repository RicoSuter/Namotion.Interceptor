namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// The outcome of searching a unit for the "SunS" marker: the chain, or why none was read.
/// </summary>
/// <param name="Chain">The chain, or <c>null</c> when no marker was found.</param>
/// <param name="AddressWithoutMarker">
/// The address that answered without the marker and ended the search, or <c>null</c> when a chain was read or the device
/// rejected every marker address.
/// </param>
internal readonly record struct SunSpecMarkerSearchResult(SunSpecChain? Chain, int? AddressWithoutMarker)
{
    private static readonly string AllRejectedCause =
        $"no \"SunS\" marker at {string.Join(", ", SunSpecChainReader.MarkerAddresses[..^1])} or {SunSpecChainReader.MarkerAddresses[^1]} (all reads rejected)";

    /// <summary>
    /// Gets why no chain was read, for the log and the status, such as <c>no "SunS" marker at 40000</c>.
    /// </summary>
    public string MissingCause => AddressWithoutMarker is { } address ? $"no \"SunS\" marker at {address}" : AllRejectedCause;
}
