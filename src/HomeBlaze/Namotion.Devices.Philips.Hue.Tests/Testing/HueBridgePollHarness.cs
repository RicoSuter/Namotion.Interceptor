using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;

namespace Namotion.Devices.Philips.Hue.Tests.Testing;

/// <summary>
/// A bridge attached to an application context whose polls are answered by a <see cref="FakeHueBridgeHandler"/>.
/// The bridge's connection loop never runs: the test drives the poll directly.
/// </summary>
internal sealed class HueBridgePollHarness : IAsyncDisposable
{
    private readonly ServiceProvider _serviceProvider;
    private readonly HttpClient _httpClient;

    private HueBridgePollHarness(ServiceProvider serviceProvider, IInterceptorSubjectContext context, HueBridge bridge, HttpClient httpClient)
    {
        _serviceProvider = serviceProvider;
        _httpClient = httpClient;
        Context = context;
        Bridge = bridge;
    }

    public IInterceptorSubjectContext Context { get; }

    public HueBridge Bridge { get; }

    /// <summary>
    /// Creates a bridge with 40 lights, 10 rooms, 5 zones, 12 dimmer switches with 4 buttons each and 3 motion
    /// sensors. When <paramref name="changedLightCount"/> is not 0, the first lights alternate between two states per poll.
    /// </summary>
    public static HueBridgePollHarness Create(int changedLightCount)
    {
        var services = new ServiceCollection().AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        var context = SubjectContextFactory.Create(services);
        var serviceProvider = services.BuildServiceProvider();

        var bridge = new HueBridge(NullLogger<HueBridge>.Instance) { BridgeId = "test-bridge-id" };
        _ = new HueTestRoot(context) { Bridge = bridge };

        var payloads = new HueBridgePayloads(
            lightCount: 40, roomCount: 10, zoneCount: 5, buttonDeviceCount: 12, buttonsPerDevice: 4, motionSensorCount: 3);
        var unchanged = payloads.Create(changedLightCount, variant: 0);
        var handler = changedLightCount == 0
            ? new FakeHueBridgeHandler(unchanged)
            : new FakeHueBridgeHandler(unchanged, payloads.Create(changedLightCount, variant: 1));
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1/") };

        return new HueBridgePollHarness(serviceProvider, context, bridge, httpClient);
    }

    public Task PollAsync() => Bridge.PollDevicesAsync(_httpClient, CancellationToken.None);

    public async ValueTask DisposeAsync()
    {
        _httpClient.Dispose();
        await _serviceProvider.DisposeAsync();
    }
}
