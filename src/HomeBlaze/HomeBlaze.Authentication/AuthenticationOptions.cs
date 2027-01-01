namespace HomeBlaze.Authentication;

/// <summary>The <c>Authentication</c> settings of <c>appsettings</c>.</summary>
public sealed class AuthenticationOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "Authentication";

    /// <summary>The path of the database file; null for <c>authentication.db</c> in the data directory.</summary>
    public string? Database { get; set; }

    /// <summary>Networks (CIDR) of reverse proxies whose forwarded headers are trusted.</summary>
    public string[] ForwardedHeadersKnownNetworks { get; set; } = [];

    /// <summary>Addresses of reverse proxies whose forwarded headers are trusted.</summary>
    public string[] ForwardedHeadersKnownProxies { get; set; } = [];

    /// <summary>
    /// The user name, trimmed and lowercased, of the person every visitor is signed in as; null, the default and the value of
    /// an empty name, to let people sign in themselves. While it names a person who need not change their password and whom no
    /// administrator locked, the external MCP endpoint also accepts requests without a key.
    /// </summary>
    /// <remarks>Gives everyone who reaches the instance by an IP address or as <c>localhost</c> that access, so set it only for test instances.</remarks>
    public string? AutoSignIn
    {
        get;
        set => field = string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();
    }
}
