using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.UniFi.Model;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.UniFi;

/// <summary>
/// One radio of a UniFi access point, keyed by its band (2.4GHz, 5GHz or 6GHz).
/// </summary>
[InterceptorSubject]
public partial class UniFiRadio : ITitleProvider
{
    public UniFiRadio(string band)
    {
        Band = band;
        Channel = null;
        ChannelWidth = null;
        Standard = null;
        TransmitRetries = null;
    }

    [State(Position = 400)]
    public partial string Band { get; internal set; }

    [State(Position = 401)]
    public partial int? Channel { get; internal set; }

    /// <summary>
    /// The channel width, in megahertz.
    /// </summary>
    [State(Position = 402)]
    public partial int? ChannelWidth { get; internal set; }

    [State(Position = 403)]
    public partial string? Standard { get; internal set; }

    /// <summary>
    /// The share of transmissions that were retries, in percent.
    /// </summary>
    [State(Position = 404, Unit = StateUnit.Percent)]
    public partial decimal? TransmitRetries { get; internal set; }

    [Derived]
    public string? Title => $"Radio {Band}";

    internal void Update(RadioInfo info)
    {
        Band = info.Band;
        Channel = info.Channel;
        ChannelWidth = info.ChannelWidth;
        Standard = info.Standard;
        TransmitRetries = info.TransmitRetries;
    }
}
