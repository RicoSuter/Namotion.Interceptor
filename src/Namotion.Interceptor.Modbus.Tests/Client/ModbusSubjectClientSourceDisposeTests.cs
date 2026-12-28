using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Connectors.Monitoring;
using Namotion.Interceptor.Modbus.Client;
using Namotion.Interceptor.Modbus.Tests.Testing;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace Namotion.Interceptor.Modbus.Tests.Client;

[Trait("Category", "Integration")]
[Collection(ModbusIntegrationCollection.Name)]
public class ModbusSubjectClientSourceDisposeTests
{
    [Fact]
    public async Task WhenAMonitorsUnregisterThrowsOnDispose_ThenTheSourceStillReleasesItsProperties()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        server.SetHoldingRegister<ushort>(1, 42);

        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithSourceMonitoring();
        var source = CreateSource(new ModbusSubjectClientSourceTests.TestDevice(context), server.Port);
        await source.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(
            () => source.Diagnostics.ClaimedPropertyCount > 0,
            message: "The source should claim its properties.");

        var monitor = context.GetSourceMonitor();
        monitor.CompleteSourceRegistration();

        // A second source, never started, keeps the wait's scope walk running once the source under test
        // is unregistered, which is exactly when the walk has to throw.
        monitor.Register(CreateSource(new ModbusSubjectClientSourceTests.TestDevice(context), server.Port));
        var hold = monitor.DeferWaitCompletion();
        monitor.CompleteSourceRegistration();
        _ = monitor.WaitForSynchronizationAsync(new PoisonAnchor(context), CancellationToken.None);
        Assert.Throws<InvalidOperationException>(hold.Dispose);

        // Act & Assert
        Assert.Throws<InvalidOperationException>(source.Dispose);
        Assert.Equal(0, source.Diagnostics.ClaimedPropertyCount);
    }

    private static ModbusSubjectClientSource CreateSource(IInterceptorSubject subject, int port)
        => subject.CreateModbusClientSource(
            new ModbusClientConfiguration
            {
                Host = "127.0.0.1",
                Port = port,
                PollingInterval = TimeSpan.FromMilliseconds(100)
            },
            NullLogger.Instance);
}
