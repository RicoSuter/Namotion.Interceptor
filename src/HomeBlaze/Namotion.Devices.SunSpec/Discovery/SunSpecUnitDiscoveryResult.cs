namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// The outcome of discovering one unit.
/// </summary>
internal enum SunSpecUnitDiscoveryResult
{
    /// <summary>The unit has a model chain, which was read.</summary>
    Found,

    /// <summary>The unit has no "SunS" marker: an address answered without it, or every marker address was rejected.</summary>
    NoMarker,

    /// <summary>The unit was skipped for another reason, such as a malformed chain or a gateway that cannot reach it.</summary>
    Skipped
}
