using HomeBlaze.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.SunSpec.Models;
using Namotion.Devices.SunSpec.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.SunSpec.Tests;

/// <summary>
/// What wakes the status loop. The first poll comes an hour after the initial load, so no poll wakes it during a test.
/// </summary>
[Trait("Category", "Integration")]
[Collection(SunSpecIntegrationCollection.Name)]
public class SunSpecDeviceStatusTests
{
    private static readonly TimeSpan PollingInterval = TimeSpan.FromHours(1);

    private static Task<HostedSunSpecDevice> StartAsync(SunSpecTestServer server, FakeTimeProvider clock, Action<SunSpecDevice>? configure = null)
    {
        server.Start((1, new SunSpecTestChain()
            .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "Vendor" }, length: 65)
            .AddModel(103, new Dictionary<string, object?> { ["W"] = 1500, ["W_SF"] = 0 })));
        return HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.PollingInterval = PollingInterval;
            device.Clock = clock;
            configure?.Invoke(device);
        });
    }

    // The status check that follows the signal of the initial load may still be outstanding: the one before it can already
    // see the poll time.
    private static Task WaitForInitialLoadAsync(SunSpecDevice device)
        => AsyncTestHelpers.WaitUntilAsync(
            () => device is { Status: ServiceStatus.Running, IsConnected: true, LastUpdated: not null, AreValuesCleared: false },
            message: "The initial load should show without a poll.");

    [Fact]
    public async Task WhenNothingHappens_ThenTheStatusIsNotChecked()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        await using var host = await StartAsync(server, new FakeTimeProvider());
        await WaitForInitialLoadAsync(host.Device);

        // Act & Assert: a status check sets the property back. The signal of the initial load may still cause one, so the
        // text is written until it stays for an interval.
        await AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                var isUnchecked = host.Device.StatusMessage == "Unchecked";
                host.Device.StatusMessage = "Unchecked";
                return isUnchecked;
            },
            pollInterval: TimeSpan.FromSeconds(3),
            message: "The status should not be checked without a signal.");
    }

    [Fact]
    public async Task WhenNoDataArrivesForTheValueExpiryAndTheMargin_ThenTheSourceEndsAtTheDeadline()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        using var server = new SunSpecTestServer();
        await using var host = await StartAsync(server, clock);
        await WaitForInitialLoadAsync(host.Device);
        var valueExpiry = SunSpecDevice.GetValueExpiry(PollingInterval, host.Device.MinimumValueExpiry);

        // Act: one advance, so a deadline that was not armed for it is never reached.
        clock.Advance(valueExpiry + SunSpecDevice.NoDataMargin);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.StatusMessage?.StartsWith("The device delivered no data for ", StringComparison.Ordinal) == true,
            message: "The source should end once no data arrived for the value expiry and the margin.");
    }

    [Fact]
    public async Task WhenOnlyTheValueExpiryPassed_ThenTheSourceStaysForAPollThatIsDue()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        using var server = new SunSpecTestServer();
        await using var host = await StartAsync(server, clock);
        await WaitForInitialLoadAsync(host.Device);

        // Act
        clock.Advance(SunSpecDevice.GetValueExpiry(PollingInterval, host.Device.MinimumValueExpiry));

        // Assert
        var sourceEnd = await Record.ExceptionAsync(() =>
            AsyncTestHelpers.WaitUntilAsync(() => !host.Device.HasSource, TimeSpan.FromSeconds(1)));
        Assert.IsType<TimeoutException>(sourceEnd);
    }

    [Fact]
    public async Task WhenAConfiguredUnitIsMissing_ThenTheStatusNamesItAndTheRediscoveryStartsAtItsDeadline()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        using var server = new SunSpecTestServer(1, 2);
        await using var host = await StartAsync(server, clock, device =>
        {
            device.UnitIds = [1, 2];
            device.RediscoveryReconnectDelay = TimeSpan.Zero;
        });
        await WaitForInitialLoadAsync(host.Device);
        Assert.StartsWith("Unit 2 not found", host.Device.StatusMessage, StringComparison.Ordinal);
        var discoveryCount = host.Device.DiscoveryCount;

        // Act: the rediscovery interval is the polling interval, which is longer than its minimum.
        clock.Advance(PollingInterval);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.DiscoveryCount == discoveryCount + 1, message: "The device should discover again.");
        await WaitForInitialLoadAsync(host.Device);
        Assert.StartsWith("Unit 2 not found", host.Device.StatusMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheConfigurationIsApplied_ThenTheSourceRestartsWithoutWaitingForAPoll()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        await using var host = await StartAsync(server, new FakeTimeProvider());
        await WaitForInitialLoadAsync(host.Device);

        // Act
        host.Device.UnitIds = [0];
        await host.Device.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device is { HasSource: false, StatusMessage: "Unit IDs must be between 1 and 247" },
            message: "The device should apply the configuration at once.");
    }
}
