using Microsoft.AspNetCore.Identity;

namespace HomeBlaze.Authentication.Internal;

/// <summary>What the code that writes users and keys with Identity shares.</summary>
internal static class IdentityStorage
{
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
}
