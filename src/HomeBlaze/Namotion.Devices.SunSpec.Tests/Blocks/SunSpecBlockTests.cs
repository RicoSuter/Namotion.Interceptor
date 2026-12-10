using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.SunSpec.Blocks;
using Namotion.Devices.SunSpec.Blocks.Definitions;
using Namotion.Devices.SunSpec.Tests.Testing;
using Namotion.Interceptor.Modbus;
using Namotion.Interceptor.Modbus.Attributes;
using Namotion.Interceptor.Registry;

namespace Namotion.Devices.SunSpec.Tests.Blocks;

public class SunSpecBlockTests
{
    [Fact]
    public void WhenBatteryBlockIsAttached_ThenItsPointsAreReadOnlyLowWordFirstProperties()
    {
        // Arrange
        var definition = SunSpecBlockDefinitions.GetBuiltIn()["solaredge_battery"];
        var block = TestRoot.Attach(new SunSpecBlock("Battery1", definition, 57600, 1));

        // Act
        block.EnsureProperties();

        // Assert
        var registered = block.TryGetRegisteredSubject()!;
        var power = registered.TryGetProperty("Power")!;
        var attribute = power.ReflectionAttributes.OfType<ModbusRegisterAttribute>().Single();
        Assert.Equal(0x74, attribute.Address);
        Assert.Equal(ModbusWordOrder.LowWordFirst, attribute.WordOrder);
        Assert.Equal(ModbusAccess.ReadOnly, attribute.Access);
        var charged = registered.TryGetProperty("LifetimeChargedEnergy")!;
        Assert.True(charged.ReflectionAttributes.OfType<StateAttribute>().Single().IsCumulative);
        Assert.Equal(ModbusNotAvailableValue.UnsignedMaximum, charged.ReflectionAttributes.OfType<ModbusRegisterAttribute>().Single().NotAvailableValue);
        Assert.Null(registered.TryGetProperty("Reserved2"));
        Assert.Equal("Battery 0xE100", block.Title);
    }

    [Theory]
    [InlineData(55.5, 0.555)]
    [InlineData(120.0, null)]
    [InlineData(-1.0, null)]
    public void WhenValueIsOutsideItsRange_ThenNullIsStored(double raw, double? expected)
    {
        // Arrange
        var definition = SunSpecBlockDefinitions.GetBuiltIn()["solaredge_battery"];
        var block = TestRoot.Attach(new SunSpecBlock("Battery1", definition, 57600, 1));
        block.EnsureProperties();
        var property = block.TryGetRegisteredSubject()!.TryGetProperty("StateOfEnergy")!;

        // Act (the converter delivers the percentage as a fraction: raw * 0.01)
        property.SetValue((decimal)raw * 0.01m);

        // Assert
        Assert.Equal(expected is null ? null : (decimal?)(decimal)expected.Value, (decimal?)property.GetValue());
    }

    [Fact]
    public void WhenRangesOfBatteryBlockAreComputed_ThenTheGapIsNotRead()
    {
        // Act
        var ranges = SunSpecBlockRanges.GetReadRanges(SunSpecBlockDefinitions.GetBuiltIn()["solaredge_battery"], maximumGap: 2);

        // Assert
        Assert.Equal([(0, 0x4C), (0x6C, 0x1E)], ranges);
    }

    [Fact]
    public void WhenRangeIsLongerThanOneRequest_ThenItIsSplit()
    {
        // Arrange
        var definition = SunSpecBlockDefinitionsTests.Parse("""
            { "name": "long", "group": { "name": "long", "points": [ { "name": "Text", "type": "string", "size": 200 } ] } }
            """);

        // Act
        var ranges = SunSpecBlockRanges.GetReadRanges(definition, maximumGap: 2);

        // Assert
        Assert.Equal([(0, 125), (125, 75)], ranges);
    }

    [Fact]
    public void WhenContiguousPointsExceedOneRequest_ThenRangesStartOnPointBoundaries()
    {
        // Arrange
        var points = string.Join(", ", Enumerable.Range(0, 63).Select(index => $$"""{ "name": "P{{index}}", "type": "float32", "size": 2 }"""));
        var definition = SunSpecBlockDefinitionsTests.Parse($$"""{ "name": "floats", "group": { "name": "floats", "points": [ {{points}} ] } }""");

        // Act
        var ranges = SunSpecBlockRanges.GetReadRanges(definition, maximumGap: 2);

        // Assert
        Assert.Equal([(0, 124), (124, 2)], ranges);
    }
}
