namespace Namotion.Devices.Shelly.Bluetooth.BTHome;

/// <summary>
/// The outcome of <see cref="BTHomeParser.TryParse"/>.
/// </summary>
internal enum BTHomeParseStatus
{
    /// <summary>The objects were read up to the end, or up to the first unknown or truncated object.</summary>
    Parsed,

    /// <summary>The device information byte names a BTHome version other than 2.</summary>
    UnsupportedVersion,

    /// <summary>The service data is empty, or too short for an encrypted packet.</summary>
    Truncated,

    /// <summary>The service data is longer than the 255 bytes Bluetooth LE service data can have.</summary>
    TooLong,

    /// <summary>The packet is encrypted and no key was given.</summary>
    EncryptedWithoutKey,

    /// <summary>The tag did not match, such as for a wrong key or a corrupted packet.</summary>
    DecryptionFailed
}
