using System.Collections.Immutable;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.DeviceDatabase;

/// <summary>
/// A device as the device database describes it, with its conditional texts evaluated for one product, firmware and
/// SDK version.
/// </summary>
/// <param name="ManufacturerId">The manufacturer ID that was looked up.</param>
/// <param name="ProductType">The product type that was looked up.</param>
/// <param name="ProductId">The product ID that was looked up.</param>
/// <param name="Manufacturer">The manufacturer name.</param>
/// <param name="Label">The short product name, usually the model number.</param>
/// <param name="Description">The product description, or null when the database has none for this product.</param>
/// <param name="FirmwareMin">The lowest firmware version the description applies to.</param>
/// <param name="FirmwareMax">The highest firmware version the description applies to.</param>
/// <param name="Inclusion">How to include the device, or null.</param>
/// <param name="Exclusion">How to exclude the device, or null.</param>
/// <param name="Reset">How to reset the device to factory defaults, or null.</param>
/// <param name="WakeUp">How to wake up the device, or null.</param>
/// <param name="ManualUrl">The http or https link to the manual, or null.</param>
/// <param name="Comments">The comments that apply to this product, firmware and SDK version.</param>
public sealed record ZWaveDeviceDescription(
    ushort ManufacturerId,
    ushort ProductType,
    ushort ProductId,
    string Manufacturer,
    string Label,
    string? Description,
    ZWaveFirmwareVersion FirmwareMin,
    ZWaveFirmwareVersion FirmwareMax,
    string? Inclusion,
    string? Exclusion,
    string? Reset,
    string? WakeUp,
    Uri? ManualUrl,
    ImmutableArray<ZWaveDeviceComment> Comments)
{
    /// <summary>
    /// Gets whether the other description has the same values and the same comments in the same order.
    /// </summary>
    public bool Equals(ZWaveDeviceDescription? other)
        => other is not null
           && (ManufacturerId, ProductType, ProductId, Manufacturer, Label, Description, FirmwareMin, FirmwareMax, Inclusion, Exclusion, Reset, WakeUp, ManualUrl)
           == (other.ManufacturerId, other.ProductType, other.ProductId, other.Manufacturer, other.Label, other.Description, other.FirmwareMin, other.FirmwareMax, other.Inclusion, other.Exclusion, other.Reset, other.WakeUp, other.ManualUrl)
           && ZWaveEquality.ArraysEqual(Comments, other.Comments);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ManufacturerId);
        hash.Add(ProductType);
        hash.Add(ProductId);
        hash.Add(Manufacturer, StringComparer.Ordinal);
        hash.Add(Label, StringComparer.Ordinal);
        hash.Add(Description, StringComparer.Ordinal);
        hash.Add(FirmwareMin);
        hash.Add(FirmwareMax);
        hash.Add(Inclusion, StringComparer.Ordinal);
        hash.Add(Exclusion, StringComparer.Ordinal);
        hash.Add(Reset, StringComparer.Ordinal);
        hash.Add(WakeUp, StringComparer.Ordinal);
        hash.Add(ManualUrl);
        ZWaveEquality.AddArray(ref hash, Comments);
        return hash.ToHashCode();
    }
}
