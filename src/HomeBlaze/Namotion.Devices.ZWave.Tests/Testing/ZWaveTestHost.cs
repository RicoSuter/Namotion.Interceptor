using HomeBlaze.Abstractions;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Logging;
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

    /// <summary>Gets a task that completes when the first write starts.</summary>
    internal TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets or sets a gate every write waits for before it completes; null lets writes complete at once.</summary>
    internal TaskCompletionSource? WriteGate { get; set; }

    /// <summary>Gets or sets what a write returns or throws once its gate opened; null for a successful write.</summary>
    internal Func<bool>? WriteResult { get; set; }

    /// <inheritdoc />
    public async Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _writeCount);
        WriteStarted.TrySetResult();
        if (WriteGate is { } gate)
        {
            await gate.Task;
        }

        return WriteResult?.Invoke() ?? true;
    }

    internal static ZWaveHub CreateHub(SimulatedController simulator, string? dataDirectory = null, Action<ZWaveHub>? configure = null) =>
        Create(simulator, dataDirectory, configure).Hub!;

    internal static ZWaveTestHost Create(
        SimulatedController simulator,
        string? dataDirectory = null,
        Action<ZWaveHub>? configure = null,
        ILogger<ZWaveHub>? logger = null,
        Action<IInterceptorSubjectContext>? configureContext = null)
    {
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithParents().WithRegistry().WithLifecycle();
        configureContext?.Invoke(context);
        if (dataDirectory is not null)
        {
            context.AddService<ISubjectDataDirectoryProvider>(new TestSubjectDataDirectories(dataDirectory));
        }

        var hub = new ZWaveHub(logger ?? NullLogger<ZWaveHub>.Instance, NullLoggerFactory.Instance)
        {
            TimeProvider = simulator.Time,
            TransportFactory = _ => simulator,
            PortName = "/dev/serial/by-id/simulated"
        };
        configure?.Invoke(hub);
        return new ZWaveTestHost(context) { Hub = hub };
    }

    /// <summary>
    /// Configures a hub as the configuration that <paramref name="previous"/> saved, with its home ID and data folder id.
    /// </summary>
    internal static Action<ZWaveHub> RestartedFrom(ZWaveHub previous) => hub =>
    {
        hub.HomeId = SimulatedController.HomeId;
        hub.DataDirectoryId = previous.DataDirectoryId;
    };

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
}
