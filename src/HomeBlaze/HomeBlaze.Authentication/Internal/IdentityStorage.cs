using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;

namespace HomeBlaze.Authentication.Internal;

/// <summary>What the code that writes users, keys and setup codes with Identity shares.</summary>
internal static class IdentityStorage
{
    /// <summary>The login provider of the tokens HomeBlaze stores in Identity's user tokens.</summary>
    public const string TokenLoginProvider = "HomeBlaze";

    /// <summary>Gets the descriptions of the errors of <paramref name="result"/>, joined; null when it succeeded.</summary>
    public static string? GetError(IdentityResult result) =>
        result.Succeeded ? null : string.Join(" ", result.Errors.Select(error => error.Description));

    /// <exception cref="InvalidOperationException"><paramref name="result"/> failed; the message joins its error descriptions.</exception>
    public static void ThrowIfFailed(IdentityResult result)
    {
        if (GetError(result) is { } error)
        {
            throw new InvalidOperationException(error);
        }
    }

    /// <summary>Gets the stored form of a key or a code: its SHA-256 hash in hexadecimal.</summary>
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
