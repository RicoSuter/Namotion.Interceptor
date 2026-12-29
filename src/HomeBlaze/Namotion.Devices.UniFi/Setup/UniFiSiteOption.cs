namespace Namotion.Devices.UniFi.Setup;

/// <summary>
/// A site a setup dialog offers.
/// </summary>
/// <param name="Name">The name to show: the site's name, else its internal reference, else its id.</param>
/// <param name="Value">
/// The value to store in <see cref="UniFiConsole.Site"/>: the site's internal reference, else its id; neither changes
/// when the site is renamed.
/// </param>
public sealed record UniFiSiteOption(string Name, string Value);
