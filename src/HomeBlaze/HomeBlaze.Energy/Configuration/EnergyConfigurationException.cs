namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// The configuration of an energy manager is invalid. The message names the entry and the setting.
/// </summary>
internal sealed class EnergyConfigurationException(string message) : InvalidOperationException(message);
