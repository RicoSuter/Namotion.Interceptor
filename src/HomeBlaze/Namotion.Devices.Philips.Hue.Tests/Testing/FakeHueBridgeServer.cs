using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Namotion.Devices.Philips.Hue.Tests.Testing;

/// <summary>
/// A fake bridge on 127.0.0.1 that answers over HTTPS with a self-signed certificate.
/// </summary>
internal sealed class FakeHueBridgeServer : IAsyncDisposable
{
    private readonly WebApplication _application;
    private readonly X509Certificate2 _certificate;

    private FakeHueBridgeServer(WebApplication application, X509Certificate2 certificate)
    {
        _application = application;
        _certificate = certificate;
    }

    /// <summary>The IP address of the server with its port.</summary>
    public string HostAddress { get; private set; } = string.Empty;

    /// <summary>The requests received, in order.</summary>
    public ConcurrentQueue<(string Path, string? AppKey)> Requests { get; } = new();

    /// <summary>
    /// Starts a server that answers the config resource with <paramref name="answerConfig"/>, a registration (a POST to
    /// <c>/api</c>) with <paramref name="answerRegistration"/> when given, and everything else with
    /// <paramref name="answerOther"/>, or with 404 when there is none.
    /// </summary>
    public static async Task<FakeHueBridgeServer> StartAsync(
        Func<HttpResponse, Task> answerConfig, Func<HttpResponse, Task>? answerRegistration = null, Func<HttpContext, Task>? answerOther = null)
    {
        var certificate = CreateCertificate();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(certificate)));

        var server = new FakeHueBridgeServer(builder.Build(), certificate);
        server._application.Run(async context =>
        {
            var path = context.Request.Path.Value ?? string.Empty;
            server.Requests.Enqueue((path, context.Request.Headers["hue-application-key"]));
            if (path == "/api/config")
            {
                await answerConfig(context.Response);
            }
            else if (path == "/api" && HttpMethods.IsPost(context.Request.Method) && answerRegistration is not null)
            {
                await answerRegistration(context.Response);
            }
            else if (answerOther is not null)
            {
                await answerOther(context);
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        });

        await server._application.StartAsync();
        server.HostAddress = new Uri(server._application.Urls.Single()).Authority;
        return server;
    }

    public async ValueTask DisposeAsync()
    {
        await _application.DisposeAsync();
        _certificate.Dispose();
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=test-bridge", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), null);
    }
}
