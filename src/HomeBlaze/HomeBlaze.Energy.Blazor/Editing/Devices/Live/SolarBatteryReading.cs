namespace HomeBlaze.Energy.Blazor.Editing.Devices.Live;

/// <summary>What the present powers say about the solar value.</summary>
/// <param name="IsBatteryIncluded">Whether it contains what the house battery charges and discharges.</param>
/// <param name="Solar">The solar value in W, above 0 for production.</param>
/// <param name="Battery">The power of the battery in W, above 0 while it discharges.</param>
internal sealed record SolarBatteryReading(bool IsBatteryIncluded, decimal Solar, decimal Battery);
