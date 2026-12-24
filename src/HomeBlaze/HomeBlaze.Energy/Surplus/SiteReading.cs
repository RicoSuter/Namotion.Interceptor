namespace HomeBlaze.Energy.Surplus;

/// <summary>
/// The measured power flows of a site at one moment, in W. Grid power is positive when importing.
/// Battery power is positive when discharging. Battery power and level are both set or both null.
/// </summary>
/// <param name="GridPower">Grid power in W, positive when importing.</param>
/// <param name="BatteryPower">Battery power in W, positive when discharging, or null without a battery.</param>
/// <param name="BatteryLevel">Battery charge level from 0 to 1, or null without a battery.</param>
internal sealed record SiteReading(decimal GridPower, decimal? BatteryPower, decimal? BatteryLevel);
