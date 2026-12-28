using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Luxtronik.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace Namotion.Devices.Luxtronik.Tests;

/// <summary>The run loop without a controller: nothing listens on the configured port.</summary>
public class LuxtronikHeatPumpRunTests
{
    [Fact]
    public async Task WhenHostAddressIsClearedBeforeTheRunLoopReadsIt_ThenTheStartedSourceIsStopped()
    {
        // Arrange
        var heatPump = new HeatPumpClearedBeforeItsRun();
        _ = new TestHost(CreateContext()) { HeatPump = heatPump };
        Configure(heatPump);

        // Act
        await heatPump.StartAsync(CancellationToken.None);

        try
        {
            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => heatPump.StatusMessage == "No host address configured",
                message: "The run loop should report the missing host address.");
            Assert.True(heatPump.HadSourceBeforeItsRun);
            Assert.Null(heatPump.Source);
        }
        finally
        {
            await heatPump.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenAStatusUpdateThrows_ThenTheHeatPumpReportsItAndRunsAgain()
    {
        // Arrange
        var context = CreateContext();
        context.AddService(new ThrowingStatusWrite());
        var heatPump = new LuxtronikHeatPump(NullLogger<LuxtronikHeatPump>.Instance);
        _ = new TestHost(context) { HeatPump = heatPump };
        Configure(heatPump);

        // Act - the refused connection moves the status to Error, and that write throws once.
        await heatPump.StartAsync(CancellationToken.None);

        try
        {
            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => heatPump is { Status: ServiceStatus.Error, StatusMessage: ThrowingStatusWrite.Message, Source: null },
                message: "The heat pump should report the failure.");

            // Act - the polling interval is an hour, so only the edit ends the wait before the retry.
            await heatPump.ApplyConfigurationAsync(CancellationToken.None);

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => heatPump.Source is not null, message: "The heat pump should start a new source.");
        }
        finally
        {
            await heatPump.StopAsync(CancellationToken.None);
        }
    }

    private static IInterceptorSubjectContext CreateContext()
        => InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithLifecycle();

    private static void Configure(LuxtronikHeatPump heatPump)
    {
        heatPump.HostAddress = "127.0.0.1";
        heatPump.Port = 1;
        heatPump.PollingInterval = TimeSpan.FromHours(1);
    }

    /// <summary>Applies an edit that clears the host address after the start and before the run loop.</summary>
    private sealed class HeatPumpClearedBeforeItsRun() : LuxtronikHeatPump(NullLogger<LuxtronikHeatPump>.Instance)
    {
        public bool HadSourceBeforeItsRun { get; private set; }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            HadSourceBeforeItsRun = Source is not null;
            HostAddress = null;
            await ApplyConfigurationAsync(stoppingToken);
            await base.ExecuteAsync(stoppingToken);
        }
    }
}
