using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Namotion.ZWave.DeviceDatabase;

/// <summary>
/// The embedded device index in format <see cref="CurrentFormatVersion"/>. Readers ignore properties they do not know, so later versions can add data.
/// </summary>
internal sealed record ZWaveDeviceIndex(int FormatVersion, string Source, IReadOnlyList<ZWaveDeviceIndexManufacturer> Manufacturers, IReadOnlyList<ZWaveDeviceIndexEntry> Devices)
{
    public const int CurrentFormatVersion = 1;

    /// <summary>Parses a manual link, which is an absolute http or https URL.</summary>
    public static bool TryParseManualUrl(string text, [NotNullWhen(true)] out Uri? url)
    {
        // Uri also takes a rooted path as an absolute file URI on Unix, so the scheme is checked.
        if (Uri.TryCreate(text, UriKind.Absolute, out url) && (url.Scheme == Uri.UriSchemeHttps || url.Scheme == Uri.UriSchemeHttp))
        {
            return true;
        }

        url = null;
        return false;
    }
}

internal sealed record ZWaveDeviceIndexManufacturer(ushort Id, string Name);

internal sealed record ZWaveDeviceIndexProduct(ushort ProductType, ushort ProductId);

/// <summary>A string variant: <see cref="Value"/> applies when <see cref="If"/> is null or holds.</summary>
internal sealed record ZWaveDeviceIndexVariant(string? If, string Value);

internal sealed record ZWaveDeviceIndexComment(string? If, string Level, string Text);

internal sealed record ZWaveDeviceIndexEntry(
    string File,
    ushort ManufacturerId,
    string Manufacturer,
    IReadOnlyList<ZWaveDeviceIndexProduct> Products,
    string FirmwareMin,
    string FirmwareMax,
    bool Preferred,
    IReadOnlyList<ZWaveDeviceIndexVariant> Label,
    IReadOnlyList<ZWaveDeviceIndexVariant> Description,
    IReadOnlyList<ZWaveDeviceIndexVariant> Inclusion,
    IReadOnlyList<ZWaveDeviceIndexVariant> Exclusion,
    IReadOnlyList<ZWaveDeviceIndexVariant> Reset,
    IReadOnlyList<ZWaveDeviceIndexVariant> WakeUp,
    IReadOnlyList<ZWaveDeviceIndexVariant> Manual,
    IReadOnlyList<ZWaveDeviceIndexComment> Comments);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(ZWaveDeviceIndex))]
internal sealed partial class ZWaveDeviceIndexJsonContext : JsonSerializerContext;
