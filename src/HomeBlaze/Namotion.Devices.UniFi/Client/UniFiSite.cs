namespace Namotion.Devices.UniFi.Client;

/// <summary>
/// The site a console reads: its id in the official API and its internal reference (such as <c>default</c>), which
/// names it in the internal API; the reference is null when the console reports none.
/// </summary>
internal readonly record struct UniFiSite(Guid Id, string? InternalReference);
