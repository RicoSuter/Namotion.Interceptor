using HueApi.Models;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests;

public class HueBridgeGroupChildTests
{
    [Fact]
    public void WhenChildReferencesTheLightDevice_ThenLightIsGroupChild()
    {
        // Arrange
        var light = TestHelpers.CreateLightbulb("LCT001", isOn: true);
        List<ResourceIdentifier> children = [new ResourceIdentifier { Rid = light.ResourceId }];

        // Act
        var isGroupChild = HueBridge.IsGroupChild(light, children);

        // Assert
        Assert.True(isGroupChild);
    }

    [Fact]
    public void WhenChildReferencesTheLightService_ThenLightIsGroupChild()
    {
        // Arrange
        var light = TestHelpers.CreateLightbulb("LCT001", isOn: true);
        List<ResourceIdentifier> children = [new ResourceIdentifier { Rid = Guid.NewGuid() }, new ResourceIdentifier { Rid = light.ReferenceId }];

        // Act
        var isGroupChild = HueBridge.IsGroupChild(light, children);

        // Assert
        Assert.True(isGroupChild);
    }

    [Fact]
    public void WhenChildReferencesNeither_ThenLightIsNotGroupChild()
    {
        // Arrange
        var light = TestHelpers.CreateLightbulb("LCT001", isOn: true);
        List<ResourceIdentifier> children = [new ResourceIdentifier { Rid = Guid.NewGuid() }];

        // Act
        var isGroupChild = HueBridge.IsGroupChild(light, children);

        // Assert
        Assert.False(isGroupChild);
    }
}
