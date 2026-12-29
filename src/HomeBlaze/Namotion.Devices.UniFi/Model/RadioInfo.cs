namespace Namotion.Devices.UniFi.Model;

// Band: 2.4GHz, 5GHz or 6GHz. Key: unique among the radios of a device; the first radio of a band uses the band, later ones add " 2", " 3".
internal sealed record RadioInfo(string Key, string Band, int? Channel, int? ChannelWidth, string? Standard, decimal? TransmitRetries);
