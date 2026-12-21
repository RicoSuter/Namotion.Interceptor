using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Text.Json;

namespace Namotion.ZWave.DeviceDatabase;

/// <summary>
/// Device names, descriptions and instructions from the embedded index of the zwave-js device database.
/// </summary>
/// <remarks>
/// The index is loaded on the first call. A missing or invalid index is a build defect and throws
/// <see cref="InvalidOperationException"/> on every call; otherwise no member throws.
/// </remarks>
public static class ZWaveDeviceDatabase
{
    /// <summary>The name of the embedded index resource.</summary>
    internal const string ResourceName = "Namotion.ZWave.DeviceDatabase.devices.json.gz";

    private static readonly Lazy<ZWaveDeviceLookup> Index = new(LoadEmbedded, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// Finds the description of a product: the database entries that list the product and whose firmware range
    /// contains <paramref name="firmwareVersion"/> (every entry of the product when it is null), the preferred one of
    /// them, else the first. Its conditional texts are evaluated for this product, firmware and SDK version; a condition
    /// on an unknown version is false.
    /// </summary>
    /// <param name="manufacturerId">The manufacturer ID from the Manufacturer Specific report.</param>
    /// <param name="productType">The product type from the Manufacturer Specific report.</param>
    /// <param name="productId">The product ID from the Manufacturer Specific report.</param>
    /// <param name="firmwareVersion">The firmware version of the device, or null when it is unknown.</param>
    /// <param name="sdkVersion">The Z-Wave SDK version of the device, or null when it is unknown.</param>
    /// <param name="description">
    /// The description, or null when the database does not know the product or no firmware range of the product
    /// contains <paramref name="firmwareVersion"/>.
    /// </param>
    /// <returns>Whether a description was found.</returns>
    public static bool TryFind(
        ushort manufacturerId,
        ushort productType,
        ushort productId,
        ZWaveVersion? firmwareVersion,
        ZWaveVersion? sdkVersion,
        [NotNullWhen(true)] out ZWaveDeviceDescription? description)
        => Index.Value.TryFind(new ZWaveDeviceConditionContext(manufacturerId, productType, productId, firmwareVersion, sdkVersion), out description);

    /// <summary>
    /// Gets the name of a manufacturer, or null when the database does not know it.
    /// </summary>
    public static string? GetManufacturerName(ushort manufacturerId) => Index.Value.GetManufacturerName(manufacturerId);

    /// <summary>The loaded embedded index.</summary>
    internal static ZWaveDeviceLookup Lookup => Index.Value;

    /// <summary>
    /// Reads a gzip-compressed index.
    /// </summary>
    /// <exception cref="InvalidOperationException">The stream holds no valid index of the current format version.</exception>
    internal static ZWaveDeviceLookup Load(Stream compressedIndex)
    {
        try
        {
            using var json = new GZipStream(compressedIndex, CompressionMode.Decompress);
            var index = JsonSerializer.Deserialize(json, ZWaveDeviceIndexJsonContext.Default.ZWaveDeviceIndex)
                ?? throw new InvalidOperationException("The device index is empty.");
            return ZWaveDeviceLookup.Create(index);
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException)
        {
            throw new InvalidOperationException("The device index is not valid gzip-compressed JSON.", exception);
        }
    }

    private static ZWaveDeviceLookup LoadEmbedded()
    {
        using var stream = typeof(ZWaveDeviceDatabase).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded resource {ResourceName} is missing.");
        return Load(stream);
    }
}
