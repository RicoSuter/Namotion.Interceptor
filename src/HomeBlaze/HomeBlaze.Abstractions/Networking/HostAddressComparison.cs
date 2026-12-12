namespace HomeBlaze.Abstractions.Networking;

/// <summary>
/// Compares configured host addresses, such as the address in an edit dialog with the live one, to decide whether a
/// stored secret is kept for the host.
/// </summary>
public static class HostAddressComparison
{
    /// <summary>
    /// Whether two host addresses are the same text after trimming white space, where an empty address is the same as
    /// none. Letter case counts and no name is resolved, so another spelling of the same host is another host.
    /// </summary>
    public static bool AreEqual(string? hostAddress, string? otherHostAddress) =>
        hostAddress.AsSpan().Trim().SequenceEqual(otherHostAddress.AsSpan().Trim());
}
