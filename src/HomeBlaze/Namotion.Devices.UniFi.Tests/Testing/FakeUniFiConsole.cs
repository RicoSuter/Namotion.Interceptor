using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Networking;
using Namotion.Devices.UniFi.Client;

namespace Namotion.Devices.UniFi.Tests.Testing;

/// <summary>
/// A fake UniFi console on 127.0.0.1 with a self-signed certificate that serves the fixtures over HTTPS and answers 401 to a wrong API key.
/// </summary>
internal sealed class FakeUniFiConsole : IAsyncDisposable
{
    internal const string ApiKey = "fake-console-api-key-0123456789";

    private readonly WebApplication _application;
    private readonly HttpMessageInvoker _fixtures = new(Fixtures.CreateHandler());
    private int _requestCount;

    private FakeUniFiConsole(WebApplication application)
    {
        _application = application;
    }

    internal X509Certificate2 Certificate { get; set; } = CreateCertificate();

    /// <summary>The pin of <see cref="Certificate"/>.</summary>
    internal string PublicKeyPin => CertificateInfo.Create(Certificate).Pin;

    internal int Port { get; private set; }

    internal string HostAddress => $"127.0.0.1:{Port}";

    /// <summary>Requests answered with a 302 to the given location, by absolute path.</summary>
    internal ConcurrentDictionary<string, string> Redirects { get; } = new(StringComparer.Ordinal);

    internal int RequestCount => Volatile.Read(ref _requestCount);

    internal static async Task<FakeUniFiConsole> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.Logging.ClearProviders();

        FakeUniFiConsole? fake = null;
        builder.WebHost.ConfigureKestrel(options =>
            options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps(https =>
                https.ServerCertificateSelector = (_, _) => fake!.Certificate)));

        var application = builder.Build();
        fake = new FakeUniFiConsole(application);
        application.Run(fake.HandleAsync);
        await application.StartAsync();

        var addresses = application.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        fake.Port = new Uri(addresses.First()).Port;
        return fake;
    }

    internal static X509Certificate2 CreateCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=unifi.local", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), null);
    }

    public async ValueTask DisposeAsync()
    {
        await _application.StopAsync();
        await _application.DisposeAsync();
        _fixtures.Dispose();
        Certificate.Dispose();
    }

    private async Task HandleAsync(HttpContext context)
    {
        Interlocked.Increment(ref _requestCount);

        if (Redirects.TryGetValue(context.Request.Path.Value!, out var location))
        {
            context.Response.StatusCode = StatusCodes.Status302Found;
            context.Response.Headers.Location = location;
            return;
        }

        if (context.Request.Headers["X-API-Key"] != ApiKey)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), $"https://unifi.test{context.Request.Path}{context.Request.QueryString}");
        using var response = await _fixtures.SendAsync(request, context.RequestAborted);
        context.Response.StatusCode = (int)response.StatusCode;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(await response.Content.ReadAsStringAsync(context.RequestAborted), context.RequestAborted);
    }
}
