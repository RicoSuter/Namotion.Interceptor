using System.Globalization;
using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Client;

internal static class UniFiDeviceMapper
{
    private static readonly AdoptedDeviceDetails EmptyDetails = new();
    private static readonly LatestStatisticsForADevice EmptyStatistics = new();

    internal static DeviceInfo[] Map(AdoptedDeviceOverview[] overviews, AdoptedDeviceDetails?[] details, LatestStatisticsForADevice?[] statistics)
    {
        var kinds = GetKinds(overviews, details);
        var devices = new DeviceInfo[overviews.Length];
        for (var index = 0; index < overviews.Length; index++)
        {
            devices[index] = Map(overviews[index], details[index], statistics[index], kinds[index]);
        }

        return devices;
    }

    private static DeviceInfo Map(AdoptedDeviceOverview overview, AdoptedDeviceDetails? loadedDetail, LatestStatisticsForADevice? loadedStatistic, UniFiDeviceKind kind)
    {
        var detail = loadedDetail ?? EmptyDetails;
        var statistic = loadedStatistic ?? EmptyStatistics;
        return Create(overview, detail, statistic, kind);
    }

    private static DeviceInfo Create(AdoptedDeviceOverview overview, AdoptedDeviceDetails detail, LatestStatisticsForADevice statistic, UniFiDeviceKind kind) => new(
        overview.Id!.Value.ToString(),
        UniFiClientMapper.NormalizeMacAddress(overview.MacAddress) ?? throw CreateMissingMacAddress(overview),
        overview.IpAddress,
        overview.Name,
        overview.Model,
        kind,
        overview.State?.ToString(),
        overview.State == AdoptedDeviceOverview_state.ONLINE,
        overview.FirmwareVersion,
        overview.FirmwareUpdatable,
        detail.Uplink?.DeviceId?.ToString(),
        MapPorts(detail),
        MapRadios(detail, statistic),
        statistic.UptimeSec is { } uptime ? TimeSpan.FromSeconds(uptime) : null,
        (decimal?)statistic.CpuUtilizationPct,
        (decimal?)statistic.MemoryUtilizationPct,
        statistic.Uplink?.TxRateBps,
        statistic.Uplink?.RxRateBps);

    private static UniFiResponseException CreateMissingMacAddress(AdoptedDeviceOverview overview) =>
        new("devices", null, null, consoleMessage: $"The device '{overview.Id}' has no MAC address.");

    // The gateway and accessPoint features decide first. A switching device without an uplink, or a device without any known feature,
    // is the gateway only when it is the only online device without an uplink and no device has the gateway feature; otherwise the switching feature still makes it a switch.
    private static UniFiDeviceKind[] GetKinds(AdoptedDeviceOverview[] overviews, AdoptedDeviceDetails?[] details)
    {
        var kinds = new UniFiDeviceKind[overviews.Length];
        var candidateIndex = -1;
        var candidates = 0;
        var hasGatewayFeature = false;
        for (var index = 0; index < overviews.Length; index++)
        {
            kinds[index] = GetFeatureKind(overviews[index]);
            hasGatewayFeature |= kinds[index] == UniFiDeviceKind.Gateway;
            if (kinds[index] is UniFiDeviceKind.Unknown or UniFiDeviceKind.Switch && IsGatewayCandidate(overviews[index], details[index]))
            {
                candidateIndex = index;
                candidates++;
            }
        }

        if (candidates == 1 && !hasGatewayFeature)
        {
            kinds[candidateIndex] = UniFiDeviceKind.Gateway;
        }

        return kinds;
    }

    private static UniFiDeviceKind GetFeatureKind(AdoptedDeviceOverview overview)
    {
        var features = overview.Features;
        if (features is null)
        {
            return UniFiDeviceKind.Unknown;
        }

        if (features.Contains(AdoptedDeviceOverview_features.Gateway))
        {
            return UniFiDeviceKind.Gateway;
        }

        if (features.Contains(AdoptedDeviceOverview_features.AccessPoint))
        {
            return UniFiDeviceKind.AccessPoint;
        }

        return features.Contains(AdoptedDeviceOverview_features.Switching) ? UniFiDeviceKind.Switch : UniFiDeviceKind.Unknown;
    }

    // Without the detail the uplink is unknown, so such a device never counts as the gateway.
    private static bool IsGatewayCandidate(AdoptedDeviceOverview overview, AdoptedDeviceDetails? detail) =>
        overview.State == AdoptedDeviceOverview_state.ONLINE && detail is not null && detail.Uplink?.DeviceId is null;

    private static PortInfo[] MapPorts(AdoptedDeviceDetails detail)
    {
        var ports = detail.Interfaces?.Ports;
        if (ports is null)
        {
            return [];
        }

        var result = new PortInfo[ports.Count];
        for (var index = 0; index < ports.Count; index++)
        {
            result[index] = MapPort(ports[index], index + 1);
        }

        return result;
    }

    private static PortInfo MapPort(PortOverview port, int fallbackIndex) => new(
        port.Idx ?? fallbackIndex,
        port.State?.ToString(),
        port.Connector?.ToString(),
        port.SpeedMbps,
        port.MaxSpeedMbps,
        GetPoEStandard(port.Poe?.Standard),
        port.Poe?.State?.ToString());

    private static string? GetPoEStandard(PortPoEOverview_standard? standard) => standard switch
    {
        PortPoEOverview_standard.EightZeroTwoThreeaf => "802.3af",
        PortPoEOverview_standard.EightZeroTwoThreeat => "802.3at",
        PortPoEOverview_standard.EightZeroTwoThreebt => "802.3bt",
        _ => null
    };

    private static RadioInfo[] MapRadios(AdoptedDeviceDetails detail, LatestStatisticsForADevice statistic)
    {
        var radios = detail.Interfaces?.Radios;
        if (radios is null)
        {
            return [];
        }

        var result = new List<RadioInfo>(radios.Count);
        var bandCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var radio in radios)
        {
            if (radio.FrequencyGHz is { } frequency)
            {
                var band = GetBand(frequency);
                bandCounts[band] = bandCounts.GetValueOrDefault(band) + 1;
                var key = bandCounts[band] == 1 ? band : $"{band} {bandCounts[band]}";
                result.Add(MapRadio(radio, key, band, statistic));
            }
        }

        return [.. result];
    }

    private static RadioInfo MapRadio(WirelessRadioOverview radio, string key, string band, LatestStatisticsForADevice statistic)
    {
        var retries = statistic.Interfaces?.Radios?.FirstOrDefault(candidate => candidate.FrequencyGHz is { } other && GetBand(other) == band)?.TxRetriesPct;
        return new RadioInfo(key, band, radio.Channel, radio.ChannelWidthMHz, GetWlanStandard(radio.WlanStandard), (decimal?)retries);
    }

    private static string? GetWlanStandard(WirelessRadioOverview_wlanStandard? standard) => standard switch
    {
        WirelessRadioOverview_wlanStandard.EightZeroTwoOneOnea => "802.11a",
        WirelessRadioOverview_wlanStandard.EightZeroTwoOneOneb => "802.11b",
        WirelessRadioOverview_wlanStandard.EightZeroTwoOneOneg => "802.11g",
        WirelessRadioOverview_wlanStandard.EightZeroTwoOneOnen => "802.11n",
        WirelessRadioOverview_wlanStandard.EightZeroTwoOneOneac => "802.11ac",
        WirelessRadioOverview_wlanStandard.EightZeroTwoOneOneax => "802.11ax",
        WirelessRadioOverview_wlanStandard.EightZeroTwoOneOnebe => "802.11be",
        WirelessRadioOverview_wlanStandard.EightZeroTwoOneOneah => "802.11ah",
        _ => null
    };

    /// <returns>2.4GHz, 5GHz or 6GHz; another frequency is formatted as is.</returns>
    internal static string GetBand(double frequency) => Math.Round(frequency * 10) switch
    {
        24 => "2.4GHz",
        50 => "5GHz",
        60 => "6GHz",
        _ => frequency.ToString(CultureInfo.InvariantCulture) + "GHz"
    };
}
