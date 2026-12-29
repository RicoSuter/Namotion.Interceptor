using HueApi.Models;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

public class HueGroupAggregationTests
{
    [Fact]
    public void WhenGroupHasLights_ThenLumenIsSummed()
    {
        // Arrange
        // LCT001 on => 595 lumen, LWA001 on => 806 lumen
        var light1 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 100.0);
        var light2 = TestHelpers.CreateLightbulb("LWA001", isOn: true, brightness: 100.0);

        var room = TestHelpers.CreateRoom("Living Room");
        var groupedLight = TestHelpers.CreateGroupedLight(isOn: true, brightness: 75.0);

        var group = new HueGroup(room, groupedLight, [light1, light2], null!);

        // Act
        var lumen = group.Lumen;

        // Assert
        Assert.Equal(595m + 806m, lumen);
    }

    [Fact]
    public void WhenGroupHasLightsWithSomeLumenNull_ThenSumSkipsNulls()
    {
        // Arrange
        // LCT001 on => 595 lumen, LTW001 on => null lumen
        var light1 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 100.0);
        var light2 = TestHelpers.CreateLightbulb("LTW001", isOn: true, brightness: 100.0); // LTW001 lumen is null

        var room = TestHelpers.CreateRoom();
        var groupedLight = TestHelpers.CreateGroupedLight(isOn: true);

        var group = new HueGroup(room, groupedLight, [light1, light2], null!);

        // Act
        var lumen = group.Lumen;

        // Assert - LINQ Sum on decimal? skips null values, so 595 + null = 595
        Assert.Equal(595m, lumen);
    }

    [Fact]
    public void WhenAllLightsHaveTheSameColor_ThenTheGroupReportsTheFirstLightsValues()
    {
        // Arrange
        // The color includes the brightness, so only the color temperature tells the lights apart.
        var light1 = TestHelpers.CreateColorLightbulb(x: 0.6, y: 0.3, brightness: 40.0, mirek: 200);
        var light2 = TestHelpers.CreateColorLightbulb(x: 0.6, y: 0.3, brightness: 40.0, mirek: 400);
        var group = new HueGroup(TestHelpers.CreateRoom(), null, [light1, light2], null!);

        // Act
        var color = group.Color;
        var colorTemperature = group.ColorTemperature;
        var brightness = group.Brightness;

        // Assert
        Assert.NotNull(color);
        Assert.Equal(light1.Color, color);
        Assert.NotEqual(light2.ColorTemperature, colorTemperature);
        Assert.Equal(light1.ColorTemperature, colorTemperature);
        Assert.Equal(0.4m, brightness);
    }

    [Fact]
    public void WhenLightsHaveDifferentColors_ThenColorColorTemperatureAndBrightnessAreNull()
    {
        // Arrange
        var light1 = TestHelpers.CreateColorLightbulb(x: 0.6, y: 0.3, brightness: 40.0, mirek: 200);
        var light2 = TestHelpers.CreateColorLightbulb(x: 0.2, y: 0.1, brightness: 40.0, mirek: 200);
        var group = new HueGroup(TestHelpers.CreateRoom(), null, [light1, light2], null!);

        // Act
        var color = group.Color;
        var colorTemperature = group.ColorTemperature;
        var brightness = group.Brightness;

        // Assert
        Assert.NotEqual(light1.Color, light2.Color);
        Assert.Null(color);
        Assert.Null(colorTemperature);
        Assert.Null(brightness);
    }

    [Fact]
    public void WhenOnlyOneLightHasAColor_ThenColorIsNull()
    {
        // Arrange
        var light1 = TestHelpers.CreateLightbulb("LCT001", isOn: true, brightness: 40.0, mirek: 200);
        var light2 = TestHelpers.CreateColorLightbulb(x: 0.6, y: 0.3, brightness: 40.0, mirek: 200);
        var group = new HueGroup(TestHelpers.CreateRoom(), null, [light1, light2], null!);

        // Act
        var color = group.Color;
        var colorTemperature = group.ColorTemperature;

        // Assert
        Assert.Null(color);
        Assert.Null(colorTemperature);
    }

    [Fact]
    public void WhenNoLightHasAColor_ThenColorTemperatureIsTheFirstLightsValue()
    {
        // Arrange
        var light1 = TestHelpers.CreateLightbulb("LTW001", isOn: true, brightness: 40.0, mirek: 200);
        var light2 = TestHelpers.CreateLightbulb("LTW001", isOn: true, brightness: 80.0, mirek: 400);
        var group = new HueGroup(TestHelpers.CreateRoom(), null, [light1, light2], null!);

        // Act
        var color = group.Color;
        var colorTemperature = group.ColorTemperature;
        var brightness = group.Brightness;

        // Assert
        Assert.Null(color);
        Assert.Equal(light1.ColorTemperature, colorTemperature);
        Assert.Equal(0.4m, brightness);
    }

    [Fact]
    public void WhenGroupHasNoLights_ThenColorColorTemperatureAndBrightnessAreNull()
    {
        // Arrange
        var group = new HueGroup(TestHelpers.CreateRoom(), null, [], null!);

        // Act & Assert
        Assert.Null(group.Color);
        Assert.Null(group.ColorTemperature);
        Assert.Null(group.Brightness);
    }

    [Fact]
    public void WhenGroupIsOnFromGroupedLight_ThenIsOnTrue()
    {
        // Arrange
        var room = TestHelpers.CreateRoom();
        var groupedLight = TestHelpers.CreateGroupedLight(isOn: true, brightness: 50.0);
        var group = new HueGroup(room, groupedLight, [], null!);

        // Act & Assert
        Assert.True(group.IsOn);
    }

    [Fact]
    public void WhenGroupIsOffFromGroupedLight_ThenIsOnFalse()
    {
        // Arrange
        var room = TestHelpers.CreateRoom();
        var groupedLight = TestHelpers.CreateGroupedLight(isOn: false);
        var group = new HueGroup(room, groupedLight, [], null!);

        // Act & Assert
        Assert.False(group.IsOn);
    }

    [Fact]
    public void WhenGroupedLightHasBrightness_ThenBrightnessNormalized()
    {
        // Arrange
        var room = TestHelpers.CreateRoom();
        var groupedLight = TestHelpers.CreateGroupedLight(isOn: true, brightness: 75.0);
        var group = new HueGroup(room, groupedLight, [], null!);

        // Act
        var brightness = group.Brightness;

        // Assert
        Assert.Equal(0.75m, brightness);
    }

    [Fact]
    public void WhenGroupHasNoGroupedLight_ThenIsOnNull()
    {
        // Arrange
        var room = TestHelpers.CreateRoom();
        var group = new HueGroup(room, null, [], null!);

        // Act & Assert
        Assert.Null(group.IsOn);
    }

    [Fact]
    public void WhenGroupHasTitle_ThenTitleMatchesRoomName()
    {
        // Arrange
        var room = TestHelpers.CreateRoom("Bedroom");
        var group = new HueGroup(room, null, [], null!);

        // Act & Assert
        Assert.Equal("Bedroom", group.Title);
    }
}
