using System.Text.Json.Nodes;
using Namotion.Devices.Matter.Capabilities;
using Namotion.Devices.Matter.Devices;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Capabilities;

public class MatterMeterTests
{
    private const uint TreeTopology = (uint)PowerTopology.Feature.TreeTopology;
    private const uint NodeTopology = (uint)PowerTopology.Feature.NodeTopology;
    private const uint SetTopology = (uint)PowerTopology.Feature.SetTopology;

    /// <summary>Adds the measured values to an endpoint with both measurement clusters, in wire units: mV, mA, mW, mHz and mWh.</summary>
    private static MatterNodeBuilder AddMeasurements(MatterNodeBuilder builder, ushort endpoint, uint? topology) => builder
        .Attribute(endpoint, PowerTopology.Id, Globals.Attributes.FeatureMap, topology)
        .Attribute(endpoint, ElectricalPowerMeasurement.Id, ElectricalPowerMeasurement.Attributes.Voltage, 229000)
        .Attribute(endpoint, ElectricalPowerMeasurement.Id, ElectricalPowerMeasurement.Attributes.RmsVoltage, 230000)
        .Attribute(endpoint, ElectricalPowerMeasurement.Id, ElectricalPowerMeasurement.Attributes.ActiveCurrent, 50)
        .Attribute(endpoint, ElectricalPowerMeasurement.Id, ElectricalPowerMeasurement.Attributes.ActivePower, 11500)
        .Attribute(endpoint, ElectricalPowerMeasurement.Id, ElectricalPowerMeasurement.Attributes.Frequency, 50000)
        .Attribute(endpoint, ElectricalEnergyMeasurement.Id, ElectricalEnergyMeasurement.Attributes.CumulativeEnergyImported, new JsonObject { ["0"] = 1234567 })
        .Attribute(endpoint, ElectricalEnergyMeasurement.Id, ElectricalEnergyMeasurement.Attributes.CumulativeEnergyExported, new JsonObject { ["0"] = 5 });

    private static readonly uint[] MeasurementClusters = [PowerTopology.Id, ElectricalPowerMeasurement.Id, ElectricalEnergyMeasurement.Id];

    private static MatterNodeBuilder CreatePlug(uint? topology = TreeTopology) => AddMeasurements(new MatterNodeBuilder(6, "Plug")
        .Endpoint(1, 0, [DeviceTypes.OnOffPlugInUnit], [OnOff.Id, .. MeasurementClusters])
        .Attribute(1, OnOff.Id, OnOff.Attributes.OnOff, true), 1, topology);

    /// <summary>A light on endpoint 1, a plug on endpoint 2 and an Electrical Sensor on endpoint 3 that measures what its Power Topology names.</summary>
    private static MatterNodeBuilder CreateSensorBeside(uint? topology, params int[] availableEndpoints) => AddMeasurements(new MatterNodeBuilder(6)
        .Endpoint(1, 0, [DeviceTypes.OnOffLight], OnOff.Id)
        .Endpoint(2, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
        .Endpoint(3, 0, [DeviceTypes.ElectricalSensor], MeasurementClusters)
        .Attribute(3, PowerTopology.Id, PowerTopology.Attributes.AvailableEndpoints, new JsonArray(availableEndpoints.Select(endpoint => (JsonNode)endpoint).ToArray())), 3, topology);

    [Fact]
    public async Task WhenPlugMeasuresItsOutlet_ThenItsMeterIsAPowerMeterInHomeBlazeUnits()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreatePlug().Build());

        // Assert
        var plug = Assert.IsType<MatterPlug>(session.Controller.Nodes[6].Devices[1]);
        var meter = Assert.IsType<MatterPowerMeter>(plug.Meter);
        Assert.Equal(11.5m, meter.MeasuredPower);
        Assert.Equal(1234.567m, meter.TotalImportedEnergy);
        Assert.Equal(0.005m, meter.TotalExportedEnergy);
        Assert.Equal(230m, meter.ElectricalVoltage);
        Assert.Equal(0.05m, meter.ElectricalCurrent);
        Assert.Equal(50m, meter.ElectricalFrequency);
        Assert.Null(session.Controller.Nodes[6].Meter);
    }

    [Fact]
    public async Task WhenLightMeasuresItself_ThenItsMeterIsAPowerSensorOfItsConsumption()
    {
        // Arrange
        var builder = AddMeasurements(new MatterNodeBuilder(6)
            .Endpoint(1, 0, [DeviceTypes.DimmableLight], [OnOff.Id, LevelControl.Id, .. MeasurementClusters]), 1, TreeTopology);

        // Act
        await using var session = await MatterTestSession.StartAsync(builder.Build());

        // Assert
        var meter = Assert.IsType<MatterPowerSensor>(session.Controller.Nodes[6].Devices[1].Meter);
        Assert.Equal(11.5m, meter.Power);
        Assert.Equal(1234.567m, meter.TotalConsumedEnergy);
    }

    [Fact]
    public async Task WhenElectricalSensorPartMeasuresTheNodeOfALight_ThenThePartsMeterIsAPowerSensor()
    {
        // Arrange
        var builder = AddMeasurements(new MatterNodeBuilder(6)
            .Endpoint(1, 0, [DeviceTypes.OnOffLight], OnOff.Id)
            .Endpoint(2, 1, [DeviceTypes.ElectricalSensor], MeasurementClusters), 2, NodeTopology);

        // Act
        await using var session = await MatterTestSession.StartAsync(builder.Build());

        // Assert
        var light = session.Controller.Nodes[6].Devices[1];
        Assert.IsType<MatterPowerSensor>(light.Parts[2].Meter);
        Assert.Null(light.Meter);
    }

    [Fact]
    public async Task WhenPowerStripMeasuresTheNode_ThenItsMeterIsAPowerMeter()
    {
        // Arrange
        var builder = AddMeasurements(new MatterNodeBuilder(6, "Power Strip")
            .Endpoint(1, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Endpoint(2, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id)
            .Endpoint(3, 0, [DeviceTypes.ElectricalSensor], MeasurementClusters), 3, NodeTopology);

        // Act
        await using var session = await MatterTestSession.StartAsync(builder.Build());

        // Assert
        var devices = session.Controller.Nodes[6].Devices;
        Assert.IsType<MatterPowerMeter>(devices[3].Meter);
        Assert.Null(devices[1].Meter);
        Assert.Null(devices[2].Meter);
    }

    [Theory]
    [InlineData(1, typeof(MatterPowerSensor))]
    [InlineData(2, typeof(MatterPowerMeter))]
    public async Task WhenElectricalSensorMeasuresASetOfEndpoints_ThenTheirDeviceTypesDecideTheKind(int measuredEndpoint, Type kind)
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateSensorBeside(SetTopology, measuredEndpoint).Build());

        // Assert
        Assert.IsType(kind, session.Controller.Nodes[6].Devices[3].Meter);
    }

    [Fact]
    public async Task WhenElectricalSensorHasNoPowerTopology_ThenItMeasuresItsOwnEndpoint()
    {
        // Act
        await using var session = await MatterTestSession.StartAsync(CreateSensorBeside(topology: null, 1).Build());

        // Assert
        Assert.IsType<MatterPowerMeter>(session.Controller.Nodes[6].Devices[3].Meter);
    }

    [Theory]
    [InlineData(1, typeof(MatterPowerSensor))]
    [InlineData(0, typeof(MatterPowerMeter))]
    public async Task WhenElectricalSensorMeasuresItsTree_ThenALightBelowItMakesItAPowerSensor(int lightParent, Type kind)
    {
        // Arrange
        var builder = AddMeasurements(new MatterNodeBuilder(6)
            .Endpoint(1, 0, [DeviceTypes.ElectricalSensor], MeasurementClusters)
            .Endpoint(2, (ushort)lightParent, [DeviceTypes.OnOffLight], OnOff.Id), 1, TreeTopology);

        // Act
        await using var session = await MatterTestSession.StartAsync(builder.Build());

        // Assert
        Assert.IsType(kind, session.Controller.Nodes[6].Devices[1].Meter);
    }

    [Fact]
    public async Task WhenAvailableEndpointsCannotBeRead_ThenTheNodeStaysAndTheMeterMeasuresItsOwnEndpoint()
    {
        // Arrange
        var builder = AddMeasurements(new MatterNodeBuilder(6)
            .Endpoint(1, 0, [DeviceTypes.OnOffLight], [OnOff.Id, .. MeasurementClusters])
            .Attribute(1, PowerTopology.Id, PowerTopology.Attributes.AvailableEndpoints, "not a list"), 1, SetTopology);

        // Act
        await using var session = await MatterTestSession.StartAsync(builder.Build());

        // Assert
        var meter = Assert.IsType<MatterPowerSensor>(session.Controller.Nodes[6].Devices[1].Meter);
        Assert.Equal(11.5m, meter.Power);
    }

    [Fact]
    public async Task WhenActivePowerIsUpdated_ThenTheMeterShowsIt()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreatePlug().Build());
        var meter = (MatterPowerMeter?)session.Controller.Nodes[6].Devices[1].Meter;

        // Act
        await session.SendAndWaitAsync("attribute_updated",
            new JsonArray(6, $"1/{ElectricalPowerMeasurement.Id}/{ElectricalPowerMeasurement.Attributes.ActivePower}", -2500));

        // Assert
        Assert.Equal(-2.5m, meter?.MeasuredPower);
    }

    [Fact]
    public async Task WhenEndpoint0HasMeasurements_ThenTheNodeShowsTheMeter()
    {
        // Arrange
        var builder = new MatterNodeBuilder(6)
            .Attribute(0, Descriptor.Id, Descriptor.Attributes.ServerList, new JsonArray(Descriptor.Id, BasicInformation.Id, ElectricalPowerMeasurement.Id))
            .Attribute(0, ElectricalPowerMeasurement.Id, ElectricalPowerMeasurement.Attributes.ActivePower, 2000);

        // Act
        await using var session = await MatterTestSession.StartAsync(builder.Build());

        // Assert
        var meter = Assert.IsType<MatterPowerMeter>(session.Controller.Nodes[6].Meter);
        Assert.Equal(2m, meter.MeasuredPower);
        Assert.Null(meter.TotalImportedEnergy);
    }

    [Fact]
    public async Task WhenNodeIsUpdatedWithTheSameClustersAndKind_ThenTheMeterIsKept()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreatePlug().Build());
        var plug = session.Controller.Nodes[6].Devices[1];
        var meter = plug.Meter;

        // Act
        await session.SendAndWaitAsync("node_updated", CreatePlug()
            .Attribute(1, ElectricalPowerMeasurement.Id, ElectricalPowerMeasurement.Attributes.ActivePower, 0)
            .Build());

        // Assert
        Assert.NotNull(meter);
        Assert.Same(meter, plug.Meter);
        Assert.Equal(0m, ((MatterPowerMeter)meter).MeasuredPower);
    }

    [Fact]
    public async Task WhenMeasuredEndpointsChangeTheKind_ThenTheMeterIsReplaced()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateSensorBeside(SetTopology, 2).Build());
        var sensor = session.Controller.Nodes[6].Devices[3];
        var meter = sensor.Meter;

        // Act
        await session.SendAndWaitAsync("node_updated", CreateSensorBeside(SetTopology, 1, 2).Build());

        // Assert
        Assert.IsType<MatterPowerMeter>(meter);
        var replaced = Assert.IsType<MatterPowerSensor>(sensor.Meter);
        Assert.Equal(11.5m, replaced.Power);
    }

    [Fact]
    public async Task WhenAMeasurementClusterIsAdded_ThenTheMeterIsReplaced()
    {
        // Arrange
        var withoutEnergy = AddMeasurements(new MatterNodeBuilder(6, "Plug")
            .Endpoint(1, 0, [DeviceTypes.OnOffPlugInUnit], OnOff.Id, ElectricalPowerMeasurement.Id), 1, topology: null);
        await using var session = await MatterTestSession.StartAsync(withoutEnergy.Build());
        var plug = session.Controller.Nodes[6].Devices[1];
        var meter = (MatterPowerMeter?)plug.Meter;
        var energyWithoutCluster = meter?.TotalImportedEnergy;

        // Act
        await session.SendAndWaitAsync("node_updated", CreatePlug(topology: null).Build());

        // Assert
        Assert.NotNull(meter);
        Assert.Null(energyWithoutCluster);
        Assert.Equal(11.5m, meter.MeasuredPower);
        Assert.NotSame(meter, plug.Meter);
        Assert.Equal(1234.567m, ((MatterPowerMeter)plug.Meter!).TotalImportedEnergy);
    }

    [Fact]
    public async Task WhenNodeIsUnavailable_ThenTheMeterStaysWithoutValues()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreatePlug().Build());
        var plug = session.Controller.Nodes[6].Devices[1];
        var meter = (MatterPowerMeter?)plug.Meter;

        // Act
        await session.SendAndWaitAsync("node_updated", CreatePlug().Unavailable().Build());

        // Assert
        Assert.NotNull(meter);
        Assert.Same(meter, plug.Meter);
        Assert.Null(meter.MeasuredPower);
        Assert.Null(meter.TotalImportedEnergy);
        Assert.Null(meter.ElectricalVoltage);
    }

    [Fact]
    public void WhenEnergyIsInMilliwattHours_ThenItIsConvertedToWattHours()
    {
        // Arrange
        var measurement = new ElectricalEnergyMeasurement.EnergyMeasurementStruct { Energy = 1500 };

        // Act
        var wattHours = MatterElectricalMeter.ToWattHours(measurement);

        // Assert
        Assert.Equal(1.5m, wattHours);
        Assert.Null(MatterElectricalMeter.ToWattHours(null));
    }
}
