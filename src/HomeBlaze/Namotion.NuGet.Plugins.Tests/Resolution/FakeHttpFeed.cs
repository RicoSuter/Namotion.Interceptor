using System.Net;
using System.Net.Sockets;
using System.Text;
using NuGet.Packaging;
using NuGet.Packaging.Core;

namespace Namotion.NuGet.Plugins.Tests.Resolution;

/// <summary>
/// A NuGet V3 feed over HTTP that serves the packages of a folder: the service index, the flat container and
/// registration indexes with inlined pages.
/// </summary>
internal sealed class FakeHttpFeed : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly List<(PackageIdentity Identity, string Version, byte[] Content)> _packages;
    private readonly string _baseUrl;
    private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="packageDirectory">The folder with the packages to serve. Packages added to it later are not served.</param>
    public FakeHttpFeed(string packageDirectory)
    {
        // Read once here, because a request can outlive the feed and would then hold a file open that the test deletes.
        _packages = ReadPackages(packageDirectory);

        // A unique path keeps NuGet's user-wide HTTP cache, keyed by URL, from serving the responses of another feed.
        _baseUrl = $"http://127.0.0.1:{GetFreePort()}/{Guid.NewGuid():N}/";
        _listener.Prefixes.Add(_baseUrl);
        _listener.Start();
        _ = Task.Run(AcceptAsync);
    }

    /// <summary>
    /// Gets the URL of the service index.
    /// </summary>
    public string IndexUrl => _baseUrl + "index.json";

    /// <summary>
    /// Gets the package identities that the registration lists as unlisted.
    /// </summary>
    public HashSet<PackageIdentity> UnlistedPackages { get; } = [];

    /// <summary>
    /// Gets or sets a function that is called with the path of each request below the base URL and returns the status
    /// code to answer instead of serving the request, or null to serve it. It can await before returning.
    /// </summary>
    public Func<string, Task<HttpStatusCode?>>? Intercept { get; set; }

    /// <summary>
    /// Gets a task that completes when the feed is disposed, which an intercepting function can await to hang a request.
    /// </summary>
    public Task Disposed => _disposed.Task;

    public void Dispose()
    {
        _disposed.TrySetResult();
        _listener.Close();
    }

    private async Task AcceptAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync();
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(context));
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            var path = context.Request.Url!.AbsolutePath[(new Uri(_baseUrl).AbsolutePath.Length)..];
            var statusCode = Intercept is { } intercept ? await intercept(path) : null;
            if (statusCode is null && Serve(path) is { } content)
            {
                context.Response.ContentLength64 = content.Length;
                await context.Response.OutputStream.WriteAsync(content);
            }
            else
            {
                context.Response.StatusCode = (int)(statusCode ?? HttpStatusCode.NotFound);
            }

            context.Response.Close();
        }
        catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or InvalidOperationException or IOException)
        {
            // The client went away or the feed was disposed.
        }
    }

    private byte[]? Serve(string path)
    {
        return path.Split('/') switch
        {
            ["index.json"] => Json($$"""
                {"version": "3.0.0", "resources": [
                  {"@id": "{{_baseUrl}}flat/", "@type": "PackageBaseAddress/3.0.0"},
                  {"@id": "{{_baseUrl}}registration/", "@type": "RegistrationsBaseUrl/3.6.0"}]}
                """),
            ["flat", var id, "index.json"] when GetPackages(id) is { Count: > 0 } packages =>
                Json($$"""{"versions": [{{string.Join(", ", packages.Select(package => $"\"{package.Version.ToLowerInvariant()}\""))}}]}"""),
            ["flat", var id, var version, _] =>
                GetPackages(id).FirstOrDefault(package => package.Version.Equals(version, StringComparison.OrdinalIgnoreCase)) is { Content: not null } package
                    ? package.Content
                    : null,
            ["registration", var id, "index.json"] when GetPackages(id) is { Count: > 0 } packages => Json($$"""
                {"items": [{"lower": "{{packages[0].Version}}", "upper": "{{packages[^1].Version}}", "items": [{{string.Join(", ", packages.Select(CreateRegistrationLeaf))}}]}]}
                """),
            _ => null,
        };
    }

    private string CreateRegistrationLeaf((PackageIdentity Identity, string Version, byte[] Content) package)
    {
        return $$"""{"catalogEntry": {"id": "{{package.Identity.Id}}", "version": "{{package.Version}}", "listed": {{(UnlistedPackages.Contains(package.Identity) ? "false" : "true")}} } }""";
    }

    private List<(PackageIdentity Identity, string Version, byte[] Content)> GetPackages(string id)
    {
        return _packages.Where(package => package.Identity.Id.Equals(id, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private static List<(PackageIdentity Identity, string Version, byte[] Content)> ReadPackages(string packageDirectory)
    {
        return Directory.GetFiles(packageDirectory, "*.nupkg")
            .Select(path =>
            {
                var content = File.ReadAllBytes(path);
                using var reader = new PackageArchiveReader(new MemoryStream(content));
                var identity = reader.GetIdentity();
                return (Identity: identity, Version: identity.Version.ToNormalizedString(), Content: content);
            })
            .OrderBy(package => package.Identity.Version)
            .ToList();
    }

    private static byte[] Json(string json) => Encoding.UTF8.GetBytes(json);

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
