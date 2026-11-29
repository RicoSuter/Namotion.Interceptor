using HomeBlaze.Abstractions;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>
/// Attaches a hub to a subject graph with tracking, parents, registry and lifecycle, connected to a simulated stick. The host is
/// the hub's configuration writer and counts the writes.
/// </summary>
[InterceptorSubject]
public partial class ZWaveTestHost : IConfigurationWriter
{
    private int _writeCount;

    public ZWaveTestHost()
    {
        Hub = null;
    }

    public partial ZWaveHub? Hub { get; set; }

    /// <summary>Gets how often the hub's configuration was written.</summary>
    public int WriteCount => Volatile.Read(ref _writeCount);

    /// <inheritdoc />
    public Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _writeCount);
        return Task.FromResult(true);
    }

    internal static ZWaveHub CreateHub(SimulatedController simulator, string? dataDirectory = null, Action<ZWaveHub>? configure = null) =>
        Create(simulator, dataDirectory, configure).Hub!;

    internal static ZWaveTestHost Create(SimulatedController simulator, string? dataDirectory = null, Action<ZWaveHub>? configure = null)
    {
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents().WithRegistry().WithLifecycle();
        if (dataDirectory is not null)
        {
            context.WithService<IDataDirectoryProvider>(() => new TestDataDirectory(dataDirectory));
        }

        var hub = new ZWaveHub(NullLogger<ZWaveHub>.Instance, NullLoggerFactory.Instance)
        {
            TimeProvider = simulator.Time,
            TransportFactory = _ => simulator,
            PortName = "/dev/serial/by-id/simulated"
        };
        configure?.Invoke(hub);
        return new ZWaveTestHost(context) { Hub = hub };
    }

    /// <summary>Starts the hub and stops and disposes it when the result is disposed.</summary>
    internal static async Task<IAsyncDisposable> StartAsync(ZWaveHub hub)
    {
        await hub.StartAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
        return new RunningHub(hub);
    }

    private sealed class RunningHub(ZWaveHub hub) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await hub.StopAsync(CancellationToken.None).WaitAsync(TestTimeouts.Default);
            hub.Dispose();
        }
    }

    private sealed class TestDataDirectory(string dataDirectory) : IDataDirectoryProvider
    {
        public string DataDirectory { get; } = dataDirectory;
    }
}
