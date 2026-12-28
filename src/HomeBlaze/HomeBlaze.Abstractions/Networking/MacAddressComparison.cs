namespace HomeBlaze.Abstractions.Networking;

/// <summary>
/// Compares MAC addresses in the forms devices report them, such as <c>02:AB:CD:00:00:01</c> and <c>02abcd000001</c>.
/// </summary>
public static class MacAddressComparison
{
    /// <summary>
    /// Whether two MAC addresses are the same address in any of the notations of <see cref="MacAddresses"/>; false
    /// when either is null or not a MAC address.
    /// </summary>
    public static bool AreEqual(string? macAddress, string? otherMacAddress) =>
        MacAddresses.TryParse(macAddress, out var address) &&
        MacAddresses.TryParse(otherMacAddress, out var otherAddress) &&
        address == otherAddress;
}
