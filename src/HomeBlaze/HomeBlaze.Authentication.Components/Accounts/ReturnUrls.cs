using System.Diagnostics.CodeAnalysis;

namespace HomeBlaze.Authentication.Components.Accounts;

/// <summary>Checks the page a person returns to after signing in, so that a link cannot send them to another site.</summary>
internal static class ReturnUrls
{
    /// <summary>Gets <paramref name="returnUrl"/> when it is a local path; otherwise the root of the application.</summary>
    public static string GetSafe(string? returnUrl) => IsLocal(returnUrl) ? returnUrl : "/";

    // A single leading slash: "//host" and "/\host" name another host, and browsers drop tabs and line breaks, which
    // would turn "/\t/host" into "//host".
    private static bool IsLocal([NotNullWhen(true)] string? returnUrl) =>
        returnUrl is ['/', ..] && !NamesHost(returnUrl) && !returnUrl.Any(char.IsControl);

    private static bool NamesHost(string returnUrl) => returnUrl is [_, '/' or '\\', ..];
}
