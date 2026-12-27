using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Hosting;

namespace Namotion.Devices.MyStrom.Tests;

/// <summary>
/// Runs a switch the way an application registers one. With a handler the switch sends its requests through it,
/// otherwise through its own client. Disposing it stops the host, which stops the switch's service.
/// </summary>
internal sealed class MyStromTestHost : IAsyncDisposable
{
    private readonly IHost _host;

    private MyStromTestHost(IHost host)
    {
        _host = host;
    }

    public static async Task<MyStromTestHost> StartAsync(
        MyStromSwitch subject, HttpMessageHandler? handler = null, ILogger<MyStromPoller>? logger = null)
    {
        if (handler is not null)
        {
            subject.CreateHttpClient = () => new HttpClient(handler, disposeHandler: false);
        }

        var builder = Host.CreateApplicationBuilder();
        if (logger is not null)
        {
            builder.Services.AddSingleton(logger);
        }

        builder.Services.AddSingleton(subject);
        builder.Services.AddSubject<MyStromSwitch>();

        var host = builder.Build();
        await host.StartAsync();
        return new MyStromTestHost(host);
    }

    public async ValueTask DisposeAsync()
    {
        await _host.StopAsync();
        _host.Dispose();
    }
}
