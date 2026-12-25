using HomeBlaze.Plugins.StaticAssets;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HomeBlaze.Plugins.Tests.StaticAssets;

public class PluginStaticAssetRequestHandlerTests : IDisposable
{
    private const string PackageName = "MyCompany.Sample";
    private const string ScriptContent = "export function run() {}";

    private readonly string _packageDirectory = Path.Combine(Path.GetTempPath(), "PluginStaticAssetRequestHandlerTests_" + Guid.NewGuid().ToString("N"));
    private readonly PluginStaticAssets _staticAssets = new(NullLogger<PluginStaticAssets>.Instance);
    private readonly IDisposable _registration;

    public PluginStaticAssetRequestHandlerTests()
    {
        var assetsDirectory = Path.Combine(_packageDirectory, "staticwebassets");
        Directory.CreateDirectory(Path.Combine(assetsDirectory, ".x"));
        File.WriteAllText(Path.Combine(assetsDirectory, "a.js"), ScriptContent);
        File.WriteAllText(Path.Combine(assetsDirectory, ".x", "b.js"), ScriptContent);
        File.WriteAllText(Path.Combine(assetsDirectory, ".secret"), "secret");
        File.WriteAllText(Path.Combine(_packageDirectory, "plugin.json"), "{}");

        _registration = _staticAssets.Add(PackageName, _packageDirectory);
    }

    private static DefaultHttpContext CreateContext(string method = "GET", string? ifNoneMatch = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Response.Body = new MemoryStream();
        if (ifNoneMatch is not null)
        {
            context.Request.Headers.IfNoneMatch = ifNoneMatch;
        }

        return context;
    }

    private static string ReadBody(HttpContext context) =>
        System.Text.Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());

    [Fact]
    public async Task WhenAFileOfARegisteredPackageIsRequested_ThenItIsServedWithNoCacheAndNoSniff()
    {
        // Arrange
        var context = CreateContext();

        // Act
        await PluginStaticAssetRequestHandler.HandleAsync(context, _staticAssets, PackageName, "a.js");

        // Assert
        var response = context.Response;
        Assert.Equal(StatusCodes.Status200OK, response.StatusCode);
        Assert.Equal(ScriptContent, ReadBody(context));
        Assert.Equal(ScriptContent.Length, response.ContentLength);
        Assert.Contains("javascript", response.ContentType);
        Assert.Contains("charset=utf-8", response.ContentType);
        Assert.Equal("no-cache", response.Headers.CacheControl.ToString());
        Assert.Equal("nosniff", response.Headers.XContentTypeOptions.ToString());
        Assert.StartsWith("W/\"", response.Headers.ETag.ToString());
        Assert.False(string.IsNullOrEmpty(response.Headers.LastModified.ToString()));
        Assert.False(response.Headers.ContainsKey("Content-Security-Policy"));
    }

    [Fact]
    public async Task WhenTheETagMatches_ThenTheHandlerAnswers304()
    {
        // Arrange
        var first = CreateContext();
        await PluginStaticAssetRequestHandler.HandleAsync(first, _staticAssets, PackageName, "a.js");
        var context = CreateContext(ifNoneMatch: first.Response.Headers.ETag.ToString());

        // Act
        await PluginStaticAssetRequestHandler.HandleAsync(context, _staticAssets, PackageName, "a.js");

        // Assert
        Assert.Equal(StatusCodes.Status304NotModified, context.Response.StatusCode);
        Assert.Equal(string.Empty, ReadBody(context));
        Assert.Equal(first.Response.Headers.ETag.ToString(), context.Response.Headers.ETag.ToString());
    }

    [Fact]
    public async Task WhenTheRequestIsHead_ThenOnlyHeadersAreSent()
    {
        // Arrange
        var context = CreateContext(method: "HEAD");

        // Act
        await PluginStaticAssetRequestHandler.HandleAsync(context, _staticAssets, PackageName, "a.js");

        // Assert
        var response = context.Response;
        Assert.Equal(StatusCodes.Status200OK, response.StatusCode);
        Assert.Equal(string.Empty, ReadBody(context));
        Assert.Equal(ScriptContent.Length, response.ContentLength);
        Assert.Contains("javascript", response.ContentType);
        Assert.StartsWith("W/\"", response.Headers.ETag.ToString());
    }

    [Fact]
    public async Task WhenThePackageIsNotRegistered_ThenTheHandlerAnswers404()
    {
        // Arrange
        var context = CreateContext();

        // Act
        await PluginStaticAssetRequestHandler.HandleAsync(context, _staticAssets, "MyCompany.Unknown", "a.js");

        // Assert
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
        Assert.Equal(string.Empty, ReadBody(context));
    }

    [Theory]
    [InlineData("../plugin.json")]
    [InlineData("..\\plugin.json")]
    [InlineData("%2E%2E/plugin.json")]
    [InlineData("a%2F..%2F..%2Fplugin.json")]
    [InlineData("/etc/passwd")]
    [InlineData(".x/b.js")]
    [InlineData(".secret")]
    public async Task WhenAPathLeavesThePackageFolder_ThenTheHandlerAnswers404(string path)
    {
        // Arrange
        var context = CreateContext();

        // Act
        await PluginStaticAssetRequestHandler.HandleAsync(context, _staticAssets, PackageName, path);

        // Assert
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
        Assert.Equal(string.Empty, ReadBody(context));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("missing.js")]
    public async Task WhenThePathNamesNoFile_ThenTheHandlerAnswers404(string? path)
    {
        // Arrange
        var context = CreateContext();

        // Act
        await PluginStaticAssetRequestHandler.HandleAsync(context, _staticAssets, PackageName, path);

        // Assert
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
        Assert.Equal(string.Empty, ReadBody(context));
    }

    public void Dispose()
    {
        _registration.Dispose();
        if (Directory.Exists(_packageDirectory))
        {
            try { Directory.Delete(_packageDirectory, true); } catch (IOException) { }
        }
    }
}
