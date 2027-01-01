using System.Net;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Cameras.Components.Streaming;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Cameras.Components.Tests.Streaming;

/// <summary>A web server on the loopback interface with the endpoint, for the video of one subject at the path "Video" and in the rooms.</summary>
internal sealed class CameraStreamTestServer : IAsyncDisposable
{
    /// <summary>The key of the same subject in the rooms, with what looks like an escaped character.</summary>
    public const string SpecialKey = "50%25 #1?ä";

    private readonly RecordingLogger _logger = new();
    private readonly WebApplication _application;

    /// <summary>What the browser may see.</summary>
    public TestUserPermissions Permissions { get; } = new();

    private CameraStreamTestServer(IInterceptorSubject video, CameraStreamHandler handler, HttpProtocols protocols)
    {
        var context = TestSubjects.CreateContext();
        var home = new TestHome(context) { Video = video, Garage = new TestHome(), Rooms = new() { [SpecialKey] = video } };

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.Protocols = protocols));
        builder.Logging.ClearProviders().AddProvider(new RecordingLoggerProvider(_logger));
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = Timeout.InfiniteTimeSpan); // Only the endpoint ends the requests
        builder.Services.AddSingleton(new SubjectPathResolver(context, () => home));
        builder.Services.AddSingleton<IUserPermissions>(Permissions);

        _application = builder.Build();
        _application.UseWebSockets();
        _application.MapCameraStreams(handler);
    }

    /// <summary>The scheme, host and port, as a browser sends them in the Origin header.</summary>
    public string Origin => _application.Urls.Single();

    /// <summary>What was logged at warning or above.</summary>
    public IEnumerable<string> Problems =>
        _logger.Entries.Where(entry => entry.Level >= LogLevel.Warning).Select(entry => $"{entry.Message} {entry.Exception}");

    public static async Task<CameraStreamTestServer> StartAsync(
        IInterceptorSubject video, CameraStreamHandler? handler = null, HttpProtocols protocols = HttpProtocols.Http1)
    {
        var server = new CameraStreamTestServer(video, handler ?? new CameraStreamHandler(), protocols);
        await server._application.StartAsync();
        return server;
    }

    public Task StopAsync() => _application.StopAsync();

    public ValueTask DisposeAsync() => _application.DisposeAsync();
}
