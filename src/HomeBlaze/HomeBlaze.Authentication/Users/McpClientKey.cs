using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using HomeBlaze.Authentication.Data;
using HomeBlaze.Authentication.Internal;
using HomeBlaze.Authorization;
using Microsoft.AspNetCore.Identity;

namespace HomeBlaze.Authentication.Users;

/// <summary>
/// The key of the built-in user <see cref="NameRules.McpUserName"/>, which clients of the external MCP endpoint present as
/// a bearer token; without one the endpoint is closed. Only its hash is stored, in Identity's user tokens. Changed only through the
/// <see cref="UserStore"/>, which holds the hash that requests are checked against.
/// </summary>
internal static class McpClientKey
{
    /// <summary>The login provider of the token in Identity's user tokens.</summary>
    internal const string TokenLoginProvider = "HomeBlaze";

    internal const string TokenName = "McpKey";

    private const string Prefix = "hb_";

    /// <summary>
    /// Creates a key for <paramref name="mcpUser"/>, replacing an earlier one, and returns it, which is never stored; or
    /// why it could not be stored.
    /// </summary>
    public static async Task<(string? Key, string? Error)> CreateAsync(UserManager<ApplicationUser> userManager, ApplicationUser mcpUser)
    {
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(mcpUser);

        var key = Prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var error = IdentityStorage.GetError(
            await userManager.SetAuthenticationTokenAsync(mcpUser, TokenLoginProvider, TokenName, Hash(key)));
        return error is null ? (key, null) : (null, error);
    }

    /// <summary>Removes the key of <paramref name="mcpUser"/>, if any, and returns why it could not be removed, or null.</summary>
    public static async Task<string?> RevokeAsync(UserManager<ApplicationUser> userManager, ApplicationUser mcpUser)
    {
        ArgumentNullException.ThrowIfNull(userManager);
        ArgumentNullException.ThrowIfNull(mcpUser);

        return IdentityStorage.GetError(await userManager.RemoveAuthenticationTokenAsync(mcpUser, TokenLoginProvider, TokenName));
    }

    /// <summary>
    /// Gets whether <paramref name="presented"/> hashes to <paramref name="storedHash"/>, compared in constant time; false
    /// when nothing is stored.
    /// </summary>
    internal static bool Matches(string? storedHash, string presented) =>
        storedHash is not null &&
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(storedHash), Encoding.ASCII.GetBytes(Hash(presented)));

    /// <summary>Gets the stored form of <paramref name="key"/>: its SHA-256 hash in hexadecimal.</summary>
    internal static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
