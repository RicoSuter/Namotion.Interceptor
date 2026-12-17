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
    private readonly FakeHueBridgeHandler _handler;
    private readonly HttpClient _httpClient;

    private HueBridgePollHarness(
        ServiceProvider serviceProvider, IInterceptorSubjectContext context, HueBridge bridge, FakeHueBridgeHandler handler)
    {
        _serviceProvider = serviceProvider;
        _handler = handler;
        _httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1/") };
        Context = context;
        Bridge = bridge;
    }

    public IInterceptorSubjectContext Context { get; }

    public HueBridge Bridge { get; }

    /// <summary>
    /// Creates a bridge with 40 lights, 10 rooms, 5 zones, 12 dimmer switches with 4 buttons each and 3 motion
    /// sensors. When <paramref name="firstLightChanges"/> is set, light 1 alternates per poll between on and dimmed, on
    /// the first poll, and off at full brightness.
    /// </summary>
    public static HueBridgePollHarness Create(bool firstLightChanges)
    {
        var services = new ServiceCollection().AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        var context = SubjectContextFactory.Create(services);
        var serviceProvider = services.BuildServiceProvider();

        var bridge = new HueBridge(NullLogger<HueBridge>.Instance) { BridgeId = "test-bridge-id" };
        _ = new HueTestRoot(context) { Bridge = bridge };

        var payloads = new HueBridgePayloads(
            lightCount: 40, roomCount: 10, zoneCount: 5, buttonDeviceCount: 12, buttonsPerDevice: 4, motionSensorCount: 3);
        var handler = new FakeHueBridgeHandler(
            payloads.Create(firstLightChanged: firstLightChanges),
            payloads.Create(firstLightChanged: false));

        return new HueBridgePollHarness(serviceProvider, context, bridge, handler);
    }

    public Task PollAsync()
    {
        _handler.StartPoll();
        return Bridge.PollDevicesAsync(_httpClient, CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        _httpClient.Dispose();
        await _serviceProvider.DisposeAsync();
    }
}
