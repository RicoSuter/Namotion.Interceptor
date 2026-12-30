using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.UniFi.Model;
using Namotion.Interceptor.Attributes;

namespace Namotion.Devices.UniFi;

/// <summary>
/// One radio of a UniFi access point, keyed by its band (2.4GHz, 5GHz or 6GHz), with " 2" added for a second radio of the same band.
/// </summary>
[InterceptorSubject]
public partial class UniFiRadio : ITitleProvider, IIconProvider
{
    public UniFiRadio(string key)
    {
        Key = key;
        Band = key;
        Channel = null;
        ChannelWidth = null;
        Standard = null;
        TransmitRetries = null;
    }

    /// <summary>
    /// The key in the device: the band, with " 2", " 3" added for further radios of the same band.
    /// </summary>
    internal string Key { get; }

    [State(Position = 400)]
    public partial string Band { get; internal set; }

    [State(Position = 401)]
    public partial int? Channel { get; internal set; }

    /// <summary>
    /// The channel width, in megahertz.
    /// </summary>
    [State(Position = 402, Unit = StateUnit.Megahertz)]
    public partial int? ChannelWidth { get; internal set; }

    [State(Position = 403)]
    public partial string? Standard { get; internal set; }

    /// <summary>
    /// The share of transmissions that were retries (0..1).
    /// </summary>
    [State(Position = 404, Unit = StateUnit.Percent)]
    public partial decimal? TransmitRetries { get; internal set; }

    [Derived]
    public string? Title => $"Radio {Key}";

    public string IconName => "SettingsInputAntenna";

    internal void Update(RadioInfo info)
    {
        Band = info.Band;
        Channel = info.Channel;
        ChannelWidth = info.ChannelWidth;
        Standard = info.Standard;
        TransmitRetries = info.TransmitRetries;
    }
}
