using HomeBlaze.Abstractions.Devices;

namespace HomeBlaze.Energy.Loads;

/// <summary>
/// How devices are told apart: by the serial number when they report one, otherwise by the path.
/// </summary>
internal static class DeviceIdentity
{
    private const char KindSeparator = ':';

    /// <summary>
    /// Compares canonical paths and keys. Without case, because the files of two devices that only differ in it would be the same on some platforms.
    /// </summary>
    public static StringComparer PathComparer => StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Gets the key of a device: its kind and serial number, or its path when one of them is not known.
    /// </summary>
    public static string GetKey(string? kind, string? serialNumber, string devicePath) =>
        kind is null || serialNumber is null ? devicePath : $"{kind}{KindSeparator}{serialNumber}";

    /// <summary>
    /// Splits a key into its parts. The path is empty when the key has a number, because it does not say where the device is.
    /// </summary>
    public static (string? Kind, string? SerialNumber, string DevicePath) ParseKey(string key) =>
        !key.StartsWith('/') && key.IndexOf(KindSeparator, StringComparison.Ordinal) is > 0 and var end ? (key[..end], key[(end + 1)..], string.Empty) : (null, null, key);

    /// <summary>
    /// Gets the kind of a device. The saved files contain it, so what is saved is not found anymore after the type of a device was renamed.
    /// </summary>
    public static string GetKind(object device) => device.GetType().FullName!;

    /// <summary>
    /// Whether two canonical paths or keys are the same. A missing one is the same as none.
    /// </summary>
    public static bool IsSamePath(string? first, string? second) => first is not null && PathComparer.Equals(first, second);

    /// <summary>
    /// Gets the serial number of a device, or null when it has none or it cannot be read. It can be a setting, so it says nothing until the device has
    /// answered.
    /// </summary>
    public static string? GetSerialNumber(object? device) => GetSerialNumber(device, out _);

    /// <inheritdoc cref="GetSerialNumber(object?)"/>
    /// <param name="device">The device.</param>
    /// <param name="error">What its library has thrown, or null. Nobody knows then which device it is.</param>
    public static string? GetSerialNumber(object? device, out Exception? error)
    {
        error = null;
        try
        {
            return device is IDeviceInfo { SerialNumber: { } serialNumber } && !string.IsNullOrWhiteSpace(serialNumber) ? serialNumber : null;
        }
        catch (Exception exception)
        {
            // All devices of the house are asked to find one, so a single library must not stop that.
            error = exception;
            return null;
        }
    }
}
