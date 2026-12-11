using System.Net.Sockets;
using HomeBlaze.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.SunSpec.Tests.Testing;
using Namotion.Interceptor.Modbus.Client;

namespace Namotion.Devices.SunSpec.Tests;

public class SunSpecDeviceTests
{
    [Fact]
    public void WhenConstructed_ThenDefaultsAreSet()
    {
        // Act
        var device = TestHost.CreateAttachedDevice();

        // Assert
        Assert.Equal(502, device.Port);
        Assert.Equal(new[] { 1 }, device.UnitIds);
        Assert.Equal(TimeSpan.FromSeconds(10), device.PollingInterval);
        Assert.Empty(device.Units);
        Assert.Equal("SunSpec Device", device.Title);
    }

    [Fact]
    public void WhenNameIsSet_ThenNameIsTheTitle()
    {
        // Arrange
        var device = TestHost.CreateAttachedDevice();

        // Act
        device.Name = "Inverter";

        // Assert
        Assert.Equal("Inverter", device.Title);
    }

    [Theory]
    [InlineData(100, 1000)]
    [InlineData(10000, 10000)]
    [InlineData(7200000, 3600000)]
    public void WhenPollingIntervalIsConfigured_ThenTheEffectiveIntervalIsClampedToItsLimits(int configuredMilliseconds, int expectedMilliseconds)
    {
        // Arrange
        var device = TestHost.CreateAttachedDevice();

        // Act
        device.PollingInterval = TimeSpan.FromMilliseconds(configuredMilliseconds);

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds), device.GetEffectivePollingInterval());
    }

    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { 0 })]
    [InlineData(new[] { 1, 248 })]
    public void WhenUnitIdsAreInvalid_ThenTheyAreRejected(int[] unitIds)
    {
        // Act
        var isValid = SunSpecDevice.TryGetUnitIds(unitIds, out _, out var error);

        // Assert
        Assert.False(isValid);
        Assert.NotNull(error);
    }

    [Fact]
    public void WhenUnitIdsRepeat_ThenEachIsUsedOnce()
    {
        // Act
        var isValid = SunSpecDevice.TryGetUnitIds([2, 1, 2], out var unitIds, out _);

        // Assert
        Assert.True(isValid);
        Assert.Equal(new byte[] { 2, 1 }, unitIds);
    }

    [Fact]
    public void WhenNoPathIsConfigured_ThenDefinitionsAreInTheDataDirectory()
    {
        // Arrange
        var dataDirectory = Path.Combine(Path.GetTempPath(), "sunspec-data");
        var device = TestHost.CreateAttachedDevice(dataDirectory);

        // Act
        var directory = device.GetModelDefinitionsDirectory();

        // Assert
        Assert.Equal(Path.Combine(dataDirectory, "SunSpec", "Models"), directory);
    }

    [Fact]
    public void WhenRelativePathIsConfigured_ThenItStartsAtTheDataDirectory()
    {
        // Arrange
        var dataDirectory = Path.Combine(Path.GetTempPath(), "sunspec-data");
        var device = TestHost.CreateAttachedDevice(dataDirectory);

        // Act
        device.ModelDefinitionsPath = "Vendor";

        // Assert
        Assert.Equal(Path.Combine(dataDirectory, "Vendor"), device.GetModelDefinitionsDirectory());
    }

    [Fact]
    public void WhenAbsolutePathIsConfigured_ThenItIsUsedAsIs()
    {
        // Arrange
        var device = TestHost.CreateAttachedDevice(Path.Combine(Path.GetTempPath(), "sunspec-data"));
        var path = Path.Combine(Path.GetTempPath(), "sunspec-vendor");

        // Act
        device.ModelDefinitionsPath = path;

        // Assert
        Assert.Equal(path, device.GetModelDefinitionsDirectory());
    }

    [Fact]
    public void WhenThereIsNoDataDirectory_ThenThereIsNoDefaultDefinitionsDirectory()
    {
        // Act
        var device = TestHost.CreateAttachedDevice();

        // Assert
        Assert.Null(device.GetModelDefinitionsDirectory());
    }

    [Fact]
    public void WhenSourceHasNotConnectedYet_ThenStatusIsStarting()
    {
        // Arrange
        var device = TestHost.CreateAttachedDevice();
        using var source = device.CreateModbusClientSource(new ModbusClientConfiguration { Host = "127.0.0.1" }, NullLogger.Instance);

        // Act
        device.UpdateStatus(source.Diagnostics);

        // Assert
        Assert.False(device.IsConnected);
        Assert.Equal(ServiceStatus.Starting, device.Status);
        Assert.Equal("Connecting...", device.StatusMessage);
    }

    [Theory]
    [InlineData("ConfigurationChanged", 0)]
    [InlineData("Failed", 10_000)]
    [InlineData("ChainChanged", 10_000)]
    [InlineData("Rediscovery", 1_000)]
    public void WhenTheSourceStops_ThenTheReconnectDelayDependsOnWhy(string restart, int expectedMilliseconds)
    {
        // Arrange
        var pollingInterval = TimeSpan.FromSeconds(10);

        // Act
        var delay = SunSpecDevice.GetReconnectDelay(Enum.Parse<SunSpecDevice.SourceRestart>(restart), pollingInterval, TimeSpan.FromSeconds(1));

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(expectedMilliseconds), delay);
    }

    [Theory]
    [InlineData("refused", true)]
    [InlineData("reset", true)]
    [InlineData("closed", true)]
    [InlineData("timeout", true)]
    [InlineData("malformed", true)]
    [InlineData("other", false)]
    public void WhenTheLastErrorIsChecked_ThenOnlyConnectionFailuresCount(string error, bool expected)
    {
        // Act
        var isConnectionFailure = SunSpecDevice.IsConnectionFailure(CreateError(error));

        // Assert
        Assert.Equal(expected, isConnectionFailure);
    }

    [Theory]
    [InlineData("refused", "Connection refused: the device may accept only one Modbus TCP client")]
    [InlineData("reset", "The device closed the connection")]
    [InlineData("closed", "The device closed the connection")]
    [InlineData("timeout", "The device stopped answering")]
    [InlineData("malformed", "The device answered with a reply that does not fit")]
    [InlineData("unreachable", "The device cannot be reached")]
    [InlineData("unresolved", "The device cannot be reached")]
    [InlineData("none", "The device cannot be reached")]
    public void WhenAConnectionFailureBacksOff_ThenTheStatusNamesItsCause(string error, string expectedCause)
    {
        // Act
        var cause = SunSpecDevice.GetConnectionFailureCause(error == "none" ? null : CreateError(error));

        // Assert
        Assert.Equal(expectedCause, cause);
    }

    [Theory]
    [InlineData("NoData", "refused", "The device delivered no data for 60 seconds")]
    [InlineData("NoData", "none", "The device delivered no data for 60 seconds")]
    [InlineData("Unreachable", "refused", "Connection refused: the device may accept only one Modbus TCP client")]
    public void WhenTheReconnectDelayGrows_ThenTheStatusNamesWhy(string restart, string error, string expectedCause)
    {
        // Arrange
        var valueExpiry = TimeSpan.FromSeconds(60);

        // Act
        var cause = SunSpecDevice.GetBackOffCause(
            Enum.Parse<SunSpecDevice.SourceRestart>(restart), error == "none" ? null : CreateError(error), valueExpiry);

        // Assert
        Assert.Equal(expectedCause, cause);
    }

    [Theory]
    [InlineData(5_000, 500, false)]
    [InlineData(5_000, 1_000, true)]
    [InlineData(500, 5_000, false)]
    [InlineData(1_000, 5_000, true)]
    public void WhenASourceIsCheckedForData_ThenTheTimeCountsFromTheLaterOfItsStartAndTheLastData(
        int sinceLastDataMilliseconds, int sinceSourceStartMilliseconds, bool expected)
    {
        // Arrange
        var valueExpiry = TimeSpan.FromSeconds(1);

        // Act
        var hasDeliveredNoData = SunSpecDevice.HasDeliveredNoData(
            TimeSpan.FromMilliseconds(sinceLastDataMilliseconds), TimeSpan.FromMilliseconds(sinceSourceStartMilliseconds), valueExpiry);

        // Assert
        Assert.Equal(expected, hasDeliveredNoData);
    }

    [Fact]
    public void WhenPolledDataIsObservedWhileNoUnitExists_ThenTheValuesStayCleared()
    {
        // Arrange: like a poll of a previous chain observed after a discovery found no unit.
        var device = TestHost.CreateAttachedDevice();

        // Act
        device.ObservePolledData(DateTimeOffset.UtcNow);

        // Assert
        Assert.True(device.AreValuesCleared);
    }

    [Fact]
    public void WhenPolledDataIsObservedWhileAUnitExists_ThenTheValuesAreNotCleared()
    {
        // Arrange
        var device = TestHost.CreateAttachedDevice();
        device.Units = new Dictionary<int, SunSpecUnit> { [1] = new SunSpecUnit(1) };

        // Act
        device.ObservePolledData(DateTimeOffset.UtcNow);

        // Assert
        Assert.False(device.AreValuesCleared);
    }

    private static Exception CreateError(string error) => error switch
    {
        "refused" => new SocketException((int)SocketError.ConnectionRefused),
        "reset" => new IOException("Unable to read data from the transport connection.", new SocketException((int)SocketError.ConnectionReset)),
        "unreachable" => new SocketException((int)SocketError.HostUnreachable),
        "unresolved" => new SocketException((int)SocketError.HostNotFound),
        "closed" => new EndOfStreamException(),
        "timeout" => new TimeoutException("The Modbus request did not complete.", new OperationCanceledException()),
        "malformed" => new IOException("The Modbus device sent a malformed frame.", new InvalidDataException("The Modbus device sent a malformed frame.")),
        _ => new InvalidOperationException("Something else failed.")
    };

    [Theory]
    [InlineData(0, 1, 10)]
    [InlineData(0, 30, 30)]
    [InlineData(0, 3600, 600)]
    [InlineData(10, 1, 20)]
    [InlineData(30, 30, 60)]
    [InlineData(320, 1, 600)]
    [InlineData(600, 1, 600)]
    public void WhenReconnectBackOffDelayIsComputed_ThenItStartsAtTheLongerOfPollingIntervalAndMinimumAndDoublesUpToTenMinutes(
        int previousSeconds, int pollingSeconds, int expectedSeconds)
    {
        // Arrange
        var minimumDelay = TimeSpan.FromSeconds(10);

        // Act
        var delay = SunSpecDevice.GetNextReconnectBackOffDelay(TimeSpan.FromSeconds(previousSeconds), TimeSpan.FromSeconds(pollingSeconds), minimumDelay);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), delay);
    }

    [Theory]
    [InlineData(10, 60)]
    [InlineData(30, 90)]
    public void WhenValueExpiryIsComputed_ThenItIsThreePollingIntervalsAndAtLeastTheMinimum(int pollingSeconds, int expectedSeconds)
    {
        // Arrange
        var minimum = TimeSpan.FromSeconds(60);

        // Act
        var expiry = SunSpecDevice.GetValueExpiry(TimeSpan.FromSeconds(pollingSeconds), minimum);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), expiry);
    }

    [Theory]
    [InlineData(10_000, 60_000, 6)]
    [InlineData(7_000, 60_000, 9)]
    [InlineData(200, 1_000, 5)]
    [InlineData(600, 1_000, 3)]
    [InlineData(3_600_000, 10_800_000, 3)]
    public void WhenTheValueExpiryIsSet_ThenTheMaximumUnreadCyclesCoverItAndAreAtLeastThree(int pollingMilliseconds, int expiryMilliseconds, int expectedCycles)
    {
        // Act
        var cycles = SunSpecDevice.GetMaximumUnreadCycles(TimeSpan.FromMilliseconds(pollingMilliseconds), TimeSpan.FromMilliseconds(expiryMilliseconds));

        // Assert
        Assert.Equal(expectedCycles, cycles);
    }

    [Theory]
    [InlineData(240, true, true, 60)]
    [InlineData(240, false, true, 60)]
    [InlineData(240, false, false, 240)]
    [InlineData(240, true, false, 480)]
    [InlineData(2400, true, false, 3600)]
    public void WhenADiscoveryCompletes_ThenTheRediscoveryIntervalBacksOffUntilTheFoundUnitsChange(
        int currentSeconds, bool isPlannedRediscovery, bool haveFoundUnitsChanged, int expectedSeconds)
    {
        // Arrange
        var initial = TimeSpan.FromSeconds(60);

        // Act
        var interval = SunSpecDevice.GetNextRediscoveryInterval(TimeSpan.FromSeconds(currentSeconds), initial, isPlannedRediscovery, haveFoundUnitsChanged);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), interval);
    }
}
