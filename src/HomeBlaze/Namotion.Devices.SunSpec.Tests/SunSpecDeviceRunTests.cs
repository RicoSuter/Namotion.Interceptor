using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.SunSpec.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace Namotion.Devices.SunSpec.Tests;

/// <summary>The run loop without a device: nothing listens on the configured port.</summary>
public class SunSpecDeviceRunTests
{
    [Fact]
    public async Task WhenHostAddressIsClearedBeforeTheRunLoopReadsIt_ThenTheStartedSourceIsStopped()
    {
        // Arrange
        var device = new DeviceClearedBeforeItsRun();
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithLifecycle();
        _ = new TestHost(context) { Device = device };
        device.HostAddress = "127.0.0.1";
        device.Port = 1;

        // Act
        await device.StartAsync(CancellationToken.None);

        try
        {
            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => device.StatusMessage == "No host address configured",
                message: "The run loop should report the missing host address.");
            Assert.True(device.HadSourceBeforeItsRun);
            Assert.False(device.HasSource);
        }
        finally
        {
            await device.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>Applies an edit that clears the host address after the start and before the run loop.</summary>
    private sealed class DeviceClearedBeforeItsRun() : SunSpecDevice(NullLogger<SunSpecDevice>.Instance)
    {
        public bool HadSourceBeforeItsRun { get; private set; }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            HadSourceBeforeItsRun = HasSource;
            HostAddress = null;
            await ApplyConfigurationAsync(stoppingToken);
            await base.ExecuteAsync(stoppingToken);
        }
    }
}
