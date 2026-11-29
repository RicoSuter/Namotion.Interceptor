using Xunit;

namespace Namotion.Devices.Shelly.Tests;

public class ShellyScriptDefinitionTests
{
    [Fact]
    public void WhenPhaseNettedEnergyDefinitionLoads_ThenUploadedCodeIsManagedHeaderFollowedByShippedScript()
    {
        // Arrange & Act
        var definition = ShellyScriptDefinition.PhaseNettedEnergy;
        var lines = definition.UploadedCode.Split('\n');

        // Assert
        Assert.Equal("HomeBlaze phase netted energy", definition.Name);
        Assert.Equal(ShellyScriptDefinition.ManagedHeader, lines[0]);
        Assert.StartsWith(definition.HandInstalledMarker, lines[1]);
        Assert.DoesNotContain('\r', definition.UploadedCode);
        Assert.EndsWith("\n", definition.UploadedCode);
    }

    [Fact]
    public void WhenCodeHasWindowsLineEndings_ThenUploadedCodeUsesLineFeeds()
    {
        // Arrange & Act
        var definition = new ShellyScriptDefinition("Test", "// Test script\r\nlet x = 1;", "// Test script", "Unsupported");

        // Assert
        Assert.Equal(ShellyScriptDefinition.ManagedHeader + "\n// Test script\nlet x = 1;\n", definition.UploadedCode);
    }

    [Fact]
    public void WhenCodeIsNotAscii_ThenThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => new ShellyScriptDefinition("Test", "// Grüezi\n", "// Grüezi", "Unsupported"));
    }
}
