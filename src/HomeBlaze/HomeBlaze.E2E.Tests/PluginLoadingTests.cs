using System.Net;
using HomeBlaze.E2E.Tests.Infrastructure;
using HomeBlaze.Plugins.StaticAssets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;

namespace HomeBlaze.E2E.Tests;

/// <summary>
/// E2E tests that verify NuGet plugins are loaded and displayed correctly in the browser.
/// Requires the sample plugin nupkg files to be available in the Plugins folder.
/// </summary>
[Collection(nameof(PlaywrightCollection))]
[Trait("Category", "Integration")]
public class PluginLoadingTests
{
    private const int PageLoadTimeout = 30000;
    private const int ElementVisibilityTimeout = 30000;

    private readonly PlaywrightFixture _fixture;

    public PluginLoadingTests(PlaywrightFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task WhenPluginsLoaded_ThenBothSamplePluginsAppearInPluginProvider()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await _fixture.WaitForPluginsLoadedAsync();

        // Act - Navigate to browser and open the Plugins subject
        await NavigateToPluginsAsync(page);

        // Assert - Both plugin entries should be visible in the LoadedPlugins section
        var plugin1 = page.GetByText("MyCompany.SamplePlugin1.HomeBlaze v1.0.0");
        await Assertions.Expect(plugin1).ToBeVisibleAsync(new() { Timeout = ElementVisibilityTimeout });

        var plugin2 = page.GetByText("MyCompany.SamplePlugin2.HomeBlaze v1.0.0");
        await Assertions.Expect(plugin2).ToBeVisibleAsync(new() { Timeout = ElementVisibilityTimeout });
    }

    [Fact]
    public async Task WhenPluginClicked_ThenDetailShowsHostDependenciesAndSharedAssemblies()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await _fixture.WaitForPluginsLoadedAsync();

        // Act - Navigate to browser, open Plugins, then click on SamplePlugin1
        await NavigateToPluginsAsync(page);

        var plugin1 = page.GetByText("MyCompany.SamplePlugin1.HomeBlaze v1.0.0");
        await Assertions.Expect(plugin1).ToBeVisibleAsync(new() { Timeout = ElementVisibilityTimeout });
        await plugin1.ClickAsync();

        // Assert - MyCompany.Abstractions is a host dependency, and its assembly is listed as shared
        var hostDependency = page.GetByText("MyCompany.Abstractions v1.0.0", new() { Exact = true });
        await Assertions.Expect(hostDependency).ToBeVisibleAsync(new() { Timeout = ElementVisibilityTimeout });
        var sharedAssembly = page.GetByText("MyCompany.Abstractions v1.0.0 (shared)", new() { Exact = true });
        await Assertions.Expect(sharedAssembly).ToBeVisibleAsync(new() { Timeout = ElementVisibilityTimeout });
    }

    [Fact]
    public async Task WhenPluginIsLoaded_ThenItsDeviceFileShowsAsTheRealSubject()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await _fixture.WaitForPluginsLoadedAsync();

        // Act
        await page.GotoAsync(_fixture.ServerAddress);
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        var browserLink = page.GetByRole(AriaRole.Link, new() { Name = "Browser" });
        await Assertions.Expect(browserLink).ToBeVisibleAsync(new() { Timeout = PageLoadTimeout });
        await browserLink.ClickAsync();

        // Assert - the title comes from SampleDevice1, the placeholder would show the file name
        await Assertions.Expect(page.GetByText("E2E Sample Sensor", new() { Exact = true }))
            .ToBeVisibleAsync(new() { Timeout = PageLoadTimeout });
    }

    [Fact]
    public async Task WhenAPluginWidgetIsShown_ThenItsScopedStyleApplies()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await _fixture.WaitForPluginsLoadedAsync();

        // Act
        await OpenPluginWidgetPageAsync(page);

        // Assert
        await Assertions.Expect(page.Locator(".sample-plugin-badge"))
            .ToHaveCSSAsync("color", "rgb(0, 150, 136)", new() { Timeout = ElementVisibilityTimeout });
    }

    [Fact]
    public async Task WhenAPluginWidgetIsShown_ThenItsScriptRan()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await _fixture.WaitForPluginsLoadedAsync();

        // Act
        await OpenPluginWidgetPageAsync(page);

        // Assert
        await Assertions.Expect(page.Locator(".sample-plugin-badge"))
            .ToHaveAttributeAsync("data-script-loaded", "true", new() { Timeout = ElementVisibilityTimeout });
    }

    [Fact]
    public async Task WhenAPluginScriptIsRequested_ThenThePluginEndpointServesIt()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await _fixture.WaitForPluginsLoadedAsync();

        // Act
        var response = await page.APIRequest.GetAsync(
            $"{_fixture.ServerAddress}_content/MyCompany.SamplePlugin1.HomeBlaze/SampleDevice1Widget.razor.js",
            new() { Headers = new Dictionary<string, string> { ["Accept-Encoding"] = "identity" } });

        // Assert
        // The static assets of the host send a strong ETag; only the plugin endpoint sends a weak one.
        Assert.Equal(200, response.Status);
        Assert.StartsWith("W/", response.Headers["etag"]);
        Assert.Contains("markLoaded", await response.TextAsync());
    }

    [Fact]
    public async Task WhenAVisitorIsNotSignedIn_ThenThePluginsAreNeitherNamedNorServed()
    {
        // Arrange
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");

        // Act
        using var script = await client.GetAsync(
            $"{_fixture.ServerAddress}_content/MyCompany.SamplePlugin1.HomeBlaze/SampleDevice1Widget.razor.js");
        using var page = await client.GetAsync(_fixture.ServerAddress);
        var html = await page.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, script.StatusCode);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.DoesNotContain("SamplePlugin", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAPageLoads_ThenThePluginStyleSheetIsLinked()
    {
        // Arrange
        var page = await _fixture.CreatePageAsync();
        await _fixture.WaitForPluginsLoadedAsync();

        // Act
        await page.GotoAsync(_fixture.ServerAddress);
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);

        // Assert
        // Waits, since the head content is rendered again once the page turns interactive.
        await Assertions.Expect(page.Locator(
                "head link[rel=stylesheet][href^='_content/MyCompany.SamplePlugin1.HomeBlaze/'][href$='.bundle.scp.css']"))
            .ToHaveCountAsync(1, new() { Timeout = ElementVisibilityTimeout });
    }

    [Fact]
    public async Task WhenAPluginIsRegisteredAfterThePageLoaded_ThenItsStyleSheetIsLinkedWithoutAReload()
    {
        // Arrange
        var packageName = $"E2E.LateStyles{Guid.NewGuid():N}";
        var packageDirectory = Directory.CreateTempSubdirectory("homeblaze-e2e-late-styles-");
        try
        {
            Directory.CreateDirectory(Path.Combine(packageDirectory.FullName, "staticwebassets"));
            File.WriteAllText(Path.Combine(packageDirectory.FullName, "staticwebassets", $"{packageName}.bundle.scp.css"), "");
            var staticAssets = _fixture.ServerServices.GetRequiredService<PluginStaticAssets>();
            var page = await _fixture.CreatePageAsync();
            await page.GotoAsync(_fixture.ServerAddress);
            await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
            await page.WaitUntilInteractiveAsync();
            var link = page.Locator($"head link[rel=stylesheet][href='_content/{packageName}/{packageName}.bundle.scp.css']");

            // Act
            var handle = staticAssets.Add(packageName, "1.0.0", packageDirectory.FullName);
            try
            {
                await Assertions.Expect(link).ToHaveCountAsync(1, new() { Timeout = ElementVisibilityTimeout });
            }
            finally
            {
                handle.Dispose();
            }

            // Assert
            await Assertions.Expect(link).ToHaveCountAsync(0, new() { Timeout = ElementVisibilityTimeout });
        }
        finally
        {
            packageDirectory.Delete(recursive: true);
        }
    }

    private async Task OpenPluginWidgetPageAsync(IPage page)
    {
        await page.GotoAsync($"{_fixture.ServerAddress}pages/PluginSamples/Widgets.md");
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        await page.WaitUntilInteractiveAsync();
    }

    private async Task NavigateToPluginsAsync(IPage page)
    {
        await page.GotoAsync(_fixture.ServerAddress);
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        await page.WaitUntilInteractiveAsync();

        // Navigate to the Browser page
        var browserLink = page.GetByRole(AriaRole.Link, new() { Name = "Browser" });
        await Assertions.Expect(browserLink).ToBeVisibleAsync(new() { Timeout = PageLoadTimeout });
        await browserLink.ClickAsync();
        await _fixture.WaitForUrlAsync(page, url => url.Contains("/browser"), PageLoadTimeout);

        // Click on the Plugins entry in the root subject tree; exact, so that the PluginSamples folder does not match
        var pluginsEntry = page.GetByText("Plugins", new() { Exact = true }).First;
        await Assertions.Expect(pluginsEntry).ToBeVisibleAsync(new() { Timeout = ElementVisibilityTimeout });
        await pluginsEntry.ClickAsync();

        // Wait for plugin list to render
        await Assertions.Expect(page.GetByText("MyCompany.SamplePlugin1.HomeBlaze v1.0.0"))
            .ToBeVisibleAsync(new() { Timeout = ElementVisibilityTimeout });
    }
}
