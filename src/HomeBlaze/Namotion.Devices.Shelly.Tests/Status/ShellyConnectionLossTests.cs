using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Shelly.Tests.Testing;
using Xunit;

namespace Namotion.Devices.Shelly.Tests.Status;

public class ShellyConnectionLossTests
{
    private const string FullStatus = """
        {
            "switch:0": { "id": 0, "output": true, "apower": 42.5, "aenergy": { "total": 1500.5 } },
            "cover:0": { "id": 0, "state": "stopped", "current_pos": 50, "apower": 0 },
            "input:0": { "id": 0, "state": true },
            "temperature:0": { "id": 0, "tC": 21.5 },
            "em:0": { "id": 0, "total_act_power": 250.0, "a_voltage": 230.1 },
            "sys": { "uptime": 100 }
        }
        """;

    private static ShellyDevice CreateDevice()
    {
        return new ShellyDevice(new TestHttpClientFactory(), NullLogger<ShellyDevice>.Instance) { HostAddress = "shelly.test" };
    }

    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    [Fact]
    public void WhenConnectionIsLost_ThenComponentSubjectsAreKept()
    {
        // Arrange
        var device = CreateDevice();
        device.StatusMapper.Apply(Json(FullStatus));
        var switchSubject = device.Switches.Single();
        var cover = device.Covers.Single();
        var input = device.Inputs.Single();
        var temperatureSensor = device.TemperatureSensors.Single();
        var energyMeter = device.EnergyMeter;
        var phase = energyMeter!.Phases[0];

        // Act
        device.ClearStateAfterConnectionLoss();

        // Assert
        Assert.Same(switchSubject, Assert.Single(device.Switches));
        Assert.Same(cover, Assert.Single(device.Covers));
        Assert.Same(input, Assert.Single(device.Inputs));
        Assert.Same(temperatureSensor, Assert.Single(device.TemperatureSensors));
        Assert.Same(energyMeter, device.EnergyMeter);
        Assert.Same(phase, device.EnergyMeter!.Phases[0]);
    }

    [Fact]
    public void WhenConnectionIsLost_ThenComponentValuesAreCleared()
    {
        // Arrange
        var device = CreateDevice();
        device.StatusMapper.Apply(Json(FullStatus));

        // Act
        device.ClearStateAfterConnectionLoss();

        // Assert
        var switchSubject = device.Switches.Single();
        Assert.Null(switchSubject.IsOn);
        Assert.Null(switchSubject.MeasuredPower);
        Assert.Null(switchSubject.TotalImportedEnergy);
        Assert.Null(switchSubject.LastUpdated);

        var cover = device.Covers.Single();
        Assert.Null(cover.CurrentPosition);
        Assert.Null(cover.ApiState);
        Assert.Null(cover.LastUpdated);

        Assert.Null(device.Inputs.Single().IsActive);
        Assert.Null(device.TemperatureSensors.Single().Temperature);

        Assert.Null(device.EnergyMeter!.MeasuredPower);
        Assert.Null(device.EnergyMeter.Phases[0].ElectricalVoltage);
        Assert.Null(device.EnergyMeter.LastUpdated);

        Assert.Null(device.Uptime);
    }

    [Fact]
    public void WhenStatusArrivesAfterConnectionLoss_ThenKeptSubjectsAreUpdated()
    {
        // Arrange
        var device = CreateDevice();
        device.StatusMapper.Apply(Json(FullStatus));
        var switchSubject = device.Switches.Single();
        device.ClearStateAfterConnectionLoss();

        // Act
        device.StatusMapper.Apply(Json(FullStatus));

        // Assert
        Assert.Same(switchSubject, Assert.Single(device.Switches));
        Assert.True(switchSubject.IsOn);
        Assert.Equal(42.5m, switchSubject.MeasuredPower);
    }

    [Fact]
    public void WhenConnectionIsLost_ThenKeptSwitchStillPublishesEvents()
    {
        // Arrange
        var device = CreateDevice();
        device.StatusMapper.Apply(Json(FullStatus));
        var switchSubject = device.Switches.Single();
        var events = new List<HomeBlaze.Abstractions.Devices.SwitchEvent>();
        using var subscription = switchSubject.Subscribe(System.Reactive.Observer.Create<HomeBlaze.Abstractions.Devices.SwitchEvent>(events.Add));
        device.ClearStateAfterConnectionLoss();
        device.StatusMapper.Apply(Json(FullStatus));

        // Act
        device.StatusMapper.Apply(Json("""{ "switch:0": { "id": 0, "output": false } }"""));

        // Assert
        var switchEvent = Assert.Single(events);
        Assert.False(switchEvent.IsOn);
    }

    [Fact]
    public void WhenConfigurationChanges_ThenComponentSubjectsAreDiscarded()
    {
        // Arrange
        var device = CreateDevice();
        device.StatusMapper.Apply(Json(FullStatus));

        // Act
        device.ResetForConfigurationChange();

        // Assert
        Assert.Empty(device.Switches);
        Assert.Empty(device.Covers);
        Assert.Empty(device.Inputs);
        Assert.Empty(device.TemperatureSensors);
        Assert.Null(device.EnergyMeter);
    }

    [Fact]
    public void WhenFullStatusNoLongerReportsAComponentType_ThenItsSubjectsAreRemoved()
    {
        // Arrange
        var device = CreateDevice();
        device.StatusMapper.Apply(Json(FullStatus));
        device.ClearStateAfterConnectionLoss();

        // Act
        device.StatusMapper.Apply(Json("""{ "cover:0": { "id": 0, "state": "open", "current_pos": 100 }, "sys": { "uptime": 5 } }"""));

        // Assert
        Assert.Empty(device.Switches);
        Assert.Single(device.Covers);
        Assert.Empty(device.Inputs);
        Assert.Empty(device.TemperatureSensors);
        Assert.Null(device.EnergyMeter);
    }

    [Fact]
    public void WhenPartialStatusOmitsAComponentType_ThenItsSubjectsAreKept()
    {
        // Arrange
        var device = CreateDevice();
        device.StatusMapper.Apply(Json(FullStatus));

        // Act
        device.StatusMapper.Apply(Json("""{ "cover:0": { "id": 0, "current_pos": 80 } }"""), isPartialUpdate: true);

        // Assert
        Assert.Single(device.Switches);
        Assert.Single(device.Inputs);
        Assert.Single(device.TemperatureSensors);
        Assert.NotNull(device.EnergyMeter);
    }

    [Fact]
    public void WhenComponentIndicesChangeWithTheSameCount_ThenSubjectsAreRecreatedWithTheNewIndices()
    {
        // Arrange
        var device = CreateDevice();
        device.StatusMapper.Apply(Json("""{ "switch:0": { "id": 0, "output": true } }"""));
        var previous = device.Switches.Single();

        // Act
        device.StatusMapper.Apply(Json("""{ "switch:1": { "id": 1, "output": false } }"""));

        // Assert
        var current = Assert.Single(device.Switches);
        Assert.NotSame(previous, current);
        Assert.Equal(1, current.Index);
        Assert.False(current.IsOn);
    }
}
