using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.Sonos.Tests.Testing;

/// <summary>
/// A running SonosSystem connected to a FakeSonosSpeaker, with events delivered over loopback.
/// </summary>
internal sealed class ConnectedSystem : IAsyncDisposable
{
    internal static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A host that refuses every connection. Its port is outside the range that test servers get their free ports from, so
    /// no speaker of a parallel test can answer on it.
    /// </summary>
    internal const string UnreachableHost = "127.0.0.1:1";

    private const int MaxStartAttempts = 5;

    /// <summary>
    /// The event path of the ContentDirectory subscription, whose initial event asks for a favorites read. The helpers
    /// have speakers send it before answering the SUBSCRIBE, so a started system has no read pending that a test
    /// would count.
    /// </summary>
    internal const string ContentDirectoryEventPath = "/MediaServer/ContentDirectory/Event";

    private ConnectedSystem(SonosSystem system, SonosPlayer player)
    {
        System = system;
        Player = player;
    }

    internal SonosSystem System { get; }

    internal SonosPlayer Player { get; }

    /// <summary>
    /// Returns a system for the seed that is not started. Without <paramref name="eventPort"/> it gets a port that is
    /// free now but not bound until the system starts, so another socket can take it in between; a test that needs
    /// events starts the system with <see cref="StartWithEventsAsync"/>, which replaces a system whose listener could
    /// not bind its port.
    /// </summary>
    internal static SonosSystem CreateSystem(
        string seedHost,
        int? eventPort = null,
        ILogger<SonosSystem>? logger = null,
        TimeProvider? clock = null,
        Action<SonosSystem>? configure = null)
    {
        var system = new SonosSystem(new TestHttpClientFactory(), logger ?? NullLogger<SonosSystem>.Instance)
        {
            Clock = clock ?? TimeProvider.System,
            SeedHost = seedHost,
            EventCallbackHost = "127.0.0.1",
            EventListenHost = "127.0.0.1",
            EventPort = eventPort ?? LoopbackPorts.GetFreePort(),
            RetryInterval = TimeSpan.FromSeconds(1),
            MinimumInterval = TimeSpan.FromMilliseconds(100),

            // Tests never search the real network for speakers.
            DiscoverSpeakerAsync = _ => Task.FromResult<Uri?>(null)
        };
        configure?.Invoke(system);
        return system;
    }

    internal static async Task<ConnectedSystem> StartAsync(
        FakeSonosSpeaker speaker,
        string uuid = TestFixtures.KitchenUuid,
        string room = "Küche",
        Action<SonosSystem>? configure = null,
        ILogger<SonosSystem>? logger = null,
        TimeProvider? clock = null)
    {
        speaker.RespondAsIdlePlayer(uuid, room);
        speaker.SendInitialEventBeforeAnswering(ContentDirectoryEventPath, SonosEventBodies.Properties());
        var system = await StartWithEventsAsync(
            () => CreateSystem(speaker.Host, logger: logger, clock: clock, configure: configure),
            system => IsSettled(system) && system.Players.TryGetValue(uuid, out var player) && player.Model is not null,
            "The system should connect to the fake speaker and subscribe to its events.");

        return new ConnectedSystem(system, system.Players[uuid]);
    }

    /// <summary>
    /// Whether the system is connected, an event arrived, and no favorites read an event asked for is pending.
    /// </summary>
    internal static bool IsSettled(SonosSystem system) =>
        system.IsConnected && system.AreEventsActive && !system.HasPendingFavoritesRefresh;

    /// <summary>
    /// Starts a system from <paramref name="create"/> and waits until it is ready. The system binds its event port
    /// itself, after the free port was chosen, so a system that connected without its listener is replaced by one on
    /// another port. A system that does not become ready is stopped and disposed.
    /// </summary>
    internal static async Task<SonosSystem> StartWithEventsAsync(Func<SonosSystem> create, Func<SonosSystem, bool> isReady, string message)
    {
        for (var attempt = 1; attempt <= MaxStartAttempts; attempt++)
        {
            var system = create();
            try
            {
                await system.StartAsync(CancellationToken.None);
                await AsyncTestHelpers.WaitUntilAsync(
                    () => isReady(system) || (system.IsConnected && system.ActiveEventCallbackHost is null),
                    WaitTimeout,
                    message: message);

                if (isReady(system))
                {
                    return system;
                }
            }
            catch
            {
                await StopAsync(system);
                throw;
            }

            await StopAsync(system);
        }

        throw new InvalidOperationException($"{message} The event listener found no free port.");
    }

    /// <summary>
    /// Returns a scope that stops and disposes a system the test creates and starts itself.
    /// </summary>
    internal static IAsyncDisposable Own(SonosSystem system) => new SystemScope(system);

    /// <summary>
    /// Stops and disposes a system.
    /// </summary>
    internal static async Task StopAsync(SonosSystem system)
    {
        await system.StopAsync(CancellationToken.None);
        system.Dispose();
    }

    public ValueTask DisposeAsync() => new(StopAsync(System));

    private sealed class SystemScope(SonosSystem system) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => new(StopAsync(system));
    }
}
