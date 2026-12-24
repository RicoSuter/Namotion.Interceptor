namespace HomeBlaze.E2E.Tests.Infrastructure;

/// <summary>
/// A browser that a test can run in.
/// </summary>
public enum BrowserName
{
    /// <summary>The browser of all tests.</summary>
    Chromium,

    /// <summary>The engine of Safari, which no build server installs. See <see cref="WebKitDataAttribute"/>.</summary>
    WebKit
}
