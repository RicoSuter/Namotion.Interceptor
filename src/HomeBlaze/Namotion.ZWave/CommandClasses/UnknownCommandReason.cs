namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// Why a command was not decoded.
/// </summary>
public enum UnknownCommandReason
{
    /// <summary>No definition exists for the command class and command.</summary>
    Unknown,

    /// <summary>The bytes do not match the definition, or an encapsulation's checksum or structure is invalid.</summary>
    Malformed,

    /// <summary>The command needs a feature this library does not have, such as S0 or S2 security or segmented frames.</summary>
    Unsupported
}
