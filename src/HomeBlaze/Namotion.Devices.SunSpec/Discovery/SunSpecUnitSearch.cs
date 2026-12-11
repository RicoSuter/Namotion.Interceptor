namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// What earlier discoveries learned about a unit before it is discovered again.
/// </summary>
/// <param name="KnownMarkerAddress">The address the marker was found at, the only one searched; <c>null</c> to search every allowed address.</param>
/// <param name="WasMissing">Whether the unit was missing before, so a unit that stays missing is reported once.</param>
internal readonly record struct SunSpecUnitSearch(int? KnownMarkerAddress, bool WasMissing);
