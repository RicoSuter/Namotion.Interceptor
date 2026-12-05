using Namotion.Devices.ZWave.Mapping;
using Namotion.Devices.ZWave.Tests.Testing;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave.Tests.Mapping;

public class ZWaveEndpointRoutingTests
{
    private static readonly ZWaveNodeFacts DoubleSwitchWithMeter = Facts.Node(
        Facts.Endpoint(0, 0x10, 0x01, (ZWaveCommandClassId.MultiChannel, 4), (ZWaveCommandClassId.SwitchBinary, 1), (ZWaveCommandClassId.Meter, 3), (ZWaveCommandClassId.Battery, 1)),
        Facts.Endpoint(1, 0x10, 0x01, (ZWaveCommandClassId.SwitchBinary, 1), (ZWaveCommandClassId.Meter, 3)),
        Facts.Endpoint(2, 0x10, 0x01, (ZWaveCommandClassId.SwitchBinary, 1)));

    [Fact]
    public void WhenANodeHasNoEndpoints_ThenARootReportStaysOnTheRoot()
    {
        // Arrange
        var node = Facts.Node(Facts.Endpoint(0, 0x10, 0x01, (ZWaveCommandClassId.SwitchBinary, 1)));

        // Act & Assert
        Assert.Equal((byte)0, ZWaveEndpointRouting.Resolve(node, 0, ZWaveCommandClassId.SwitchBinary));
    }

    [Fact]
    public void WhenAnEndpointReports_ThenItsReportStaysOnIt()
    {
        // Act & Assert
        Assert.Equal((byte)2, ZWaveEndpointRouting.Resolve(DoubleSwitchWithMeter, 2, ZWaveCommandClassId.SwitchBinary));
    }

    [Fact]
    public void WhenTheRootReportsACommandClassOfASingleEndpoint_ThenThatEndpointGetsIt()
    {
        // Act & Assert
        Assert.Equal((byte)1, ZWaveEndpointRouting.Resolve(DoubleSwitchWithMeter, 0, ZWaveCommandClassId.Meter));
    }

    [Fact]
    public void WhenTheRootReportsACommandClassOfSeveralEndpoints_ThenItIsIgnored()
    {
        // Act & Assert
        Assert.Null(ZWaveEndpointRouting.Resolve(DoubleSwitchWithMeter, 0, ZWaveCommandClassId.SwitchBinary));
    }

    [Fact]
    public void WhenTheRootReportsACommandClassNoEndpointHas_ThenItStaysOnTheRoot()
    {
        // Act & Assert
        Assert.Equal((byte)0, ZWaveEndpointRouting.Resolve(DoubleSwitchWithMeter, 0, ZWaveCommandClassId.Battery));
    }
}
