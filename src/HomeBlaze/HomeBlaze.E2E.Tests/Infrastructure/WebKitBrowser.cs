using Microsoft.Playwright;

namespace HomeBlaze.E2E.Tests.Infrastructure;

/// <summary>
/// Finds out whether the WebKit of the referenced version of Playwright is on this computer.
/// </summary>
internal static class WebKitBrowser
{
    private static readonly Lazy<bool> IsFound = new(Find);

    /// <summary>
    /// Whether it is installed. One of another version of Playwright does not count, because it starts but never opens a page.
    /// </summary>
    public static bool IsInstalled => IsFound.Value;

    // The attributes of the tests need it, and those cannot wait asynchronously.
    private static bool Find() => Task.Run(FindAsync).GetAwaiter().GetResult();

    private static async Task<bool> FindAsync()
    {
        using var playwright = await Playwright.CreateAsync();
        return File.Exists(playwright.Webkit.ExecutablePath);
    }
}
