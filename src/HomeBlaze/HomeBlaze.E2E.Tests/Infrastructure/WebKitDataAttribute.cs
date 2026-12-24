using System.Reflection;
using Xunit.Sdk;

namespace HomeBlaze.E2E.Tests.Infrastructure;

/// <summary>
/// The arguments of a theory that runs in WebKit, which follow <see cref="BrowserName.WebKit"/>. Skipped where the WebKit of the referenced version of Playwright is not installed.
/// </summary>
/// <remarks>
/// For what differs in Safari: which element has the focus after a click, and whether the browser keeps in place what is below a changed element.
/// </remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class WebKitDataAttribute : DataAttribute
{
    private readonly object[] _arguments;

    public WebKitDataAttribute(params object[] arguments)
    {
        _arguments = arguments;
        if (!WebKitBrowser.IsInstalled)
        {
            Skip = "The WebKit of this version of Playwright is not installed. Run 'playwright.ps1 install webkit' in the build output to run the test.";
        }
    }

    /// <inheritdoc />
    public override IEnumerable<object[]> GetData(MethodInfo testMethod) => [[BrowserName.WebKit, .. _arguments]];
}
