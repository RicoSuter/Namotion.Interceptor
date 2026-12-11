using System.Globalization;
using HomeBlaze.Abstractions.Networking;
using Namotion.Devices.UniFi.Client.Errors;
using Namotion.Devices.UniFi.Client.Generated.Models;
using Namotion.Devices.UniFi.Client.Internal;
using Namotion.Devices.UniFi.Model;

namespace Namotion.Devices.UniFi.Client.Mapping;

internal static class UniFiDeviceMapper
{
    private static readonly AdoptedDeviceDetails EmptyDetails = new();
    private static readonly LatestStatisticsForADevice EmptyStatistics = new();

    internal static DeviceInfo[] Map(
        AdoptedDeviceOverview[] overviews,
        AdoptedDeviceDetails?[] details,
        LatestStatisticsForADevice?[] statistics,
        UniFiInternalDevice?[]? internalDevices)
    {
        var kinds = GetKinds(overviews, details);
        var internalByMacAddress = UniFiInternalMapper.IndexByMacAddress(internalDevices, static device => device.MacAddress);
        var devices = new DeviceInfo[overviews.Length];
        for (var index = 0; index < overviews.Length; index++)
        {
            devices[index] = Map(overviews[index], details[index], statistics[index], kinds[index], internalByMacAddress);
        }

        return devices;
    }

    private static DeviceInfo Map(
        AdoptedDeviceOverview overview,
        AdoptedDeviceDetails? loadedDetail,
        LatestStatisticsForADevice? loadedStatistic,
        UniFiDeviceKind? kind,
        Dictionary<string, UniFiInternalDevice>? internalByMacAddress)
    {
        var detail = loadedDetail ?? EmptyDetails;
        var statistic = loadedStatistic ?? EmptyStatistics;
        var macAddress = MacAddresses.Normalize(overview.MacAddress) ?? throw CreateMissingMacAddress(overview);
        var internalDevice = internalByMacAddress?.GetValueOrDefault(macAddress);
        return new DeviceInfo(
            overview.Id!.Value.ToString(),
            macAddress,
            overview.IpAddress,
            overview.Name,
            overview.Model,
            kind,
            MapState(overview.State),
            overview.State == AdoptedDeviceOverview_state.ONLINE,
            overview.FirmwareVersion,
            overview.FirmwareUpdatable,
            detail.Uplink?.DeviceId?.ToString(),
            MapPorts(detail, internalDevice),
            MapRadios(detail, statistic),
            statistic.UptimeSec is { } uptime ? TimeSpan.FromSeconds(uptime) : null,
            ToFraction(statistic.CpuUtilizationPct),
            ToFraction(statistic.MemoryUtilizationPct),
            ToMegabitsPerSecond(statistic.Uplink?.TxRateBps),
            ToMegabitsPerSecond(statistic.Uplink?.RxRateBps),
            UniFiInternalMapper.GetTemperature(internalDevice),
            UniFiInternalMapper.GetAvailableFirmwareVersion(internalDevice));
    }

    /// <summary>Converts the API's percent (0..100) to the 0..1 scale of <c>StateUnit.Percent</c>.</summary>
    private static decimal? ToFraction(double? percent) => percent is { } value ? (decimal)value / 100m : null;

    private static decimal? ToMegabitsPerSecond(long? bitsPerSecond) => bitsPerSecond is { } value ? value / 1_000_000m : null;

    private static UniFiResponseException CreateMissingMacAddress(AdoptedDeviceOverview overview) =>
        new("devices", null, null, detail: $"The device '{overview.Id}' has no valid MAC address.");

    /// <summary>
    /// The gateway and accessPoint features decide first. A switching device without an uplink, or a device without any
    /// known feature, is the gateway only when it is the only online device without an uplink and no device has the
    /// gateway feature; otherwise the switching feature still makes it a switch. Without its detail the uplink of such
    /// a device is unknown, so its kind is null, which keeps the kind of the previous poll, and it is neither promoted
    /// to the gateway nor counted as a candidate.
    /// </summary>
    private static UniFiDeviceKind?[] GetKinds(AdoptedDeviceOverview[] overviews, AdoptedDeviceDetails?[] details)
    {
        var kinds = new UniFiDeviceKind?[overviews.Length];
        var candidateIndex = -1;
        var candidates = 0;
        var hasGatewayFeature = false;
        for (var index = 0; index < overviews.Length; index++)
        {
            var kind = GetFeatureKind(overviews[index]);
            hasGatewayFeature |= kind == UniFiDeviceKind.Gateway;
            if (kind is UniFiDeviceKind.Unknown or UniFiDeviceKind.Switch)
            {
                if (details[index] is not { } detail)
                {
                    continue;
                }

                if (IsGatewayCandidate(overviews[index], detail))
                {
                    candidateIndex = index;
                    candidates++;
                }
            }

            kinds[index] = kind;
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

    private static bool IsGatewayCandidate(AdoptedDeviceOverview overview, AdoptedDeviceDetails detail) =>
        overview.State == AdoptedDeviceOverview_state.ONLINE && detail.Uplink?.DeviceId is null;

    private static PortInfo[] MapPorts(AdoptedDeviceDetails detail, UniFiInternalDevice? internalDevice)
    {
        var ports = detail.Interfaces?.Ports;
        if (ports is null)
        {
            return [];
        }

        var internalPorts = internalDevice?.Ports;
        var result = new PortInfo[ports.Count];
        for (var index = 0; index < ports.Count; index++)
        {
            result[index] = MapPort(ports[index], index + 1, internalPorts);
        }

        return result;
    }

    private static PortInfo MapPort(PortOverview port, int fallbackIndex, UniFiInternalPort?[]? internalPorts)
    {
        var state = MapPortState(port.State);
        var index = port.Idx ?? fallbackIndex;
        return new PortInfo(
            index,
            state,
            MapConnector(port.Connector),
            // The console keeps reporting the last negotiated speed for a port that has gone down.
            state == UniFiPortState.Up ? port.SpeedMbps : null,
            port.MaxSpeedMbps,
            GetPoEStandard(port.Poe?.Standard),
            MapPoEState(port.Poe?.State),
            UniFiInternalMapper.FindPoEPower(internalPorts, index));
    }

    private static readonly Dictionary<AdoptedDeviceOverview_state, UniFiDeviceState> DeviceStates = new()
    {
        [AdoptedDeviceOverview_state.ONLINE] = UniFiDeviceState.Online,
        [AdoptedDeviceOverview_state.OFFLINE] = UniFiDeviceState.Offline,
        [AdoptedDeviceOverview_state.PENDING_ADOPTION] = UniFiDeviceState.PendingAdoption,
        [AdoptedDeviceOverview_state.UPDATING] = UniFiDeviceState.Updating,
        [AdoptedDeviceOverview_state.GETTING_READY] = UniFiDeviceState.GettingReady,
        [AdoptedDeviceOverview_state.ADOPTING] = UniFiDeviceState.Adopting,
        [AdoptedDeviceOverview_state.DELETING] = UniFiDeviceState.Deleting,
        [AdoptedDeviceOverview_state.CONNECTION_INTERRUPTED] = UniFiDeviceState.ConnectionInterrupted,
        [AdoptedDeviceOverview_state.ISOLATED] = UniFiDeviceState.Isolated,
        [AdoptedDeviceOverview_state.U5G_INCORRECT_TOPOLOGY] = UniFiDeviceState.IncorrectTopology
    };

    private static UniFiDeviceState? MapState(AdoptedDeviceOverview_state? state) =>
        state is { } value && DeviceStates.TryGetValue(value, out var mapped) ? mapped : null;

    private static UniFiPortState? MapPortState(PortOverview_state? state) => state switch
    {
        PortOverview_state.UP => UniFiPortState.Up,
        PortOverview_state.DOWN => UniFiPortState.Down,
        _ => null
    };

    private static UniFiPoEState? MapPoEState(PortPoEOverview_state? state) => state switch
    {
        PortPoEOverview_state.UP => UniFiPoEState.Up,
        PortPoEOverview_state.DOWN => UniFiPoEState.Down,
        PortPoEOverview_state.LIMITED => UniFiPoEState.Limited,
        _ => null
    };

    private static UniFiPortConnector? MapConnector(PortOverview_connector? connector) => connector switch
    {
        PortOverview_connector.RJ45 => UniFiPortConnector.Rj45,
        PortOverview_connector.SFP => UniFiPortConnector.Sfp,
        PortOverview_connector.SFPPLUS => UniFiPortConnector.SfpPlus,
        PortOverview_connector.SFP28 => UniFiPortConnector.Sfp28,
        PortOverview_connector.QSFP28 => UniFiPortConnector.Qsfp28,
        _ => null
    };

    private static string? GetPoEStandard(PortPoEOverview_standard? standard) => standard switch
    {
        PortPoEOverview_standard.EightZeroTwoThreeaf => "802.3af",
        PortPoEOverview_standard.EightZeroTwoThreeat => "802.3at",
        PortPoEOverview_standard.EightZeroTwoThreebt => "802.3bt",
        _ => null
    };

    private static IReadOnlyList<RadioInfo> MapRadios(AdoptedDeviceDetails detail, LatestStatisticsForADevice statistic)
    {
        var radios = detail.Interfaces?.Radios;
        if (radios is null)
        {
            return [];
        }

        var bandTotals = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var radio in radios)
        {
            if (radio.FrequencyGHz is { } frequency)
            {
                var band = GetBand(frequency);
                bandTotals[band] = bandTotals.GetValueOrDefault(band) + 1;
            }
        }

        var statisticsRadios = statistic.Interfaces?.Radios;
        var result = new List<RadioInfo>(radios.Count);
        var bandCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var radio in radios)
        {
            if (radio.FrequencyGHz is { } frequency)
            {
                var band = GetBand(frequency);
                var count = bandCounts[band] = bandCounts.GetValueOrDefault(band) + 1;
                var key = count == 1 ? band : $"{band} {count}";
                var retries = bandTotals[band] == 1 ? GetSingleTransmitRetries(statisticsRadios, band) : null;
                result.Add(new RadioInfo(key, band, radio.Channel, radio.ChannelWidthMHz, GetWlanStandard(radio.WlanStandard), retries));
            }
        }

        return result;
    }

    /// <returns>The retries of the only statistics radio of the band; null when none or several have the band, because
    /// the API names no radio, so the statistics of two radios on one band cannot be told apart.</returns>
    private static decimal? GetSingleTransmitRetries(List<LatestStatisticsForWirelessRadio>? statisticsRadios, string band)
    {
        if (statisticsRadios is null)
        {
            return null;
        }

        LatestStatisticsForWirelessRadio? match = null;
        foreach (var candidate in statisticsRadios)
        {
            if (candidate.FrequencyGHz is { } frequency && GetBand(frequency) == band)
            {
                if (match is not null)
                {
                    return null;
                }

                match = candidate;
            }
        }

        return ToFraction(match?.TxRetriesPct);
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
