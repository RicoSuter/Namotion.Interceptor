using Namotion.Devices.Shelly.Bluetooth;
using Xunit;
using Namotion.Devices.Shelly.Scripts;

namespace Namotion.Devices.Shelly.Tests.Scripts;

public class ShellyScriptDefinitionTests
{
    [Fact]
    public void WhenPhaseNettedEnergyDefinitionLoads_ThenUploadedCodeIsManagedHeaderFollowedByShippedScript()
    {
        // Arrange & Act
        var definition = ShellyScriptDefinition.PhaseNettedEnergy;
        var lines = definition.UploadedCode.Split('\n');

        // Assert
        Assert.Equal("HomeBlaze: Phase netted energy", definition.Name);
        Assert.Equal(
            "// Managed by HomeBlaze (phase netted energy). Changes are overwritten. Turn off the setting in HomeBlaze to remove this script.",
            definition.ManagedHeader);
        Assert.Equal(definition.ManagedHeader, lines[0]);
        Assert.StartsWith(definition.HandInstalledMarker, lines[1]);
        Assert.DoesNotContain('\r', definition.UploadedCode);
        Assert.EndsWith("\n", definition.UploadedCode);
    }

    [Fact]
    public void WhenBluetoothRelayDefinitionLoads_ThenUploadedCodeIsManagedHeaderFollowedByShippedScript()
    {
        // Arrange & Act
        var definition = ShellyScriptDefinition.BluetoothRelay;
        var lines = definition.UploadedCode.Split('\n');

        // Assert
        Assert.Equal("HomeBlaze: Bluetooth relay", definition.Name);
        Assert.Equal(
            "// Managed by HomeBlaze (Bluetooth relay). Changes are overwritten. Turn off the setting in HomeBlaze to remove this script.",
            definition.ManagedHeader);
        Assert.Equal(definition.ManagedHeader, lines[0]);
        Assert.StartsWith(definition.HandInstalledMarker, lines[1]);
        Assert.Contains($"\"{ShellyBluetoothRelay.EventName}\"", definition.UploadedCode);
        Assert.Contains("\"fcd2\"", definition.UploadedCode);
        Assert.DoesNotContain('\r', definition.UploadedCode);
    }

    [Fact]
    public void WhenCodeHasWindowsLineEndings_ThenUploadedCodeUsesLineFeeds()
    {
        // Arrange & Act
        var definition = new ShellyScriptDefinition("Test", "test", "// Test script\r\nlet x = 1;", "// Test script");

        // Assert
        Assert.Equal(definition.ManagedHeader + "\n// Test script\nlet x = 1;\n", definition.UploadedCode);
    }

    [Fact]
    public void WhenCodeIsNotAscii_ThenThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => new ShellyScriptDefinition("Test", "test", "// Grüezi\n", "// Grüezi"));
    }

    [Fact]
    public void WhenDescriptionIsNotAscii_ThenThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => new ShellyScriptDefinition("Test", "grüezi", "// Test\n", "// Test"));
    }

    [Fact]
    public void WhenDefinitionsHaveDifferentDescriptions_ThenTheirManagedHeadersDiffer()
    {
        // Arrange & Act
        var first = new ShellyScriptDefinition("First", "first", "// First\n", "// First");
        var second = new ShellyScriptDefinition("Second", "second", "// Second\n", "// Second");

        // Assert
        Assert.NotEqual(first.ManagedHeader, second.ManagedHeader);
        Assert.Contains("(first)", first.ManagedHeader);
    }
}
