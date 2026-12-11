using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.SunSpec.Blocks.Definitions;
using Namotion.Devices.SunSpec.Definitions;

namespace Namotion.Devices.SunSpec.Tests.Blocks;

public sealed class SunSpecBlockDefinitionDirectoryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "sunspec-blocks-" + Guid.NewGuid().ToString("N"));

    public SunSpecBlockDefinitionDirectoryTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void WhenBuiltInBatteryIsLoaded_ThenItsPointsSitAtTheDocumentedOffsets()
    {
        // Act
        var definition = SunSpecBlockDefinitions.GetBuiltIn()["solaredge_battery"];
        var offsets = SunSpecPointMapping.GetPropertyPoints(definition.Group, isTopLevel: false)
            .ToDictionary(point => point.Point.Name, point => point.Offset);

        // Assert
        Assert.Equal(0x8A, definition.Length);
        Assert.Equal(0x42, offsets["RatedEnergy"]);
        Assert.Equal(0x6C, offsets["AverageTemperature"]);
        Assert.Equal(0x74, offsets["Power"]);
        Assert.Equal(0x76, offsets["LifetimeDischargedEnergy"]);
        Assert.Equal(0x84, offsets["StateOfEnergy"]);
        Assert.Equal(0x88, offsets["VendorStatus"]);
    }

    [Fact]
    public void WhenUserFileHasTheSameName_ThenItReplacesTheBuiltInDefinition()
    {
        // Arrange
        File.WriteAllText(Path.Combine(_directory, "override.json"), """
            { "name": "solaredge_battery", "label": "Fixed", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }
            """);

        // Act
        var definitions = new SunSpecBlockDefinitionDirectory().Load(_directory, NullLogger.Instance);

        // Assert
        Assert.Equal("Fixed", definitions["solaredge_battery"].Label);
    }

    [Fact]
    public void WhenUserFileIsInvalid_ThenItIsIgnoredAndBuiltInsStay()
    {
        // Arrange
        File.WriteAllText(Path.Combine(_directory, "broken.json"), "{ not json");

        // Act
        var definitions = new SunSpecBlockDefinitionDirectory().Load(_directory, NullLogger.Instance);

        // Assert
        Assert.True(definitions.ContainsKey("solaredge_battery"));
    }

    [Fact]
    public void WhenFolderIsMissing_ThenOnlyBuiltInsAreLoaded()
    {
        // Act
        var definitions = new SunSpecBlockDefinitionDirectory().Load(Path.Combine(_directory, "missing"), NullLogger.Instance);

        // Assert
        Assert.Equal(SunSpecBlockDefinitions.GetBuiltIn().Keys.Order(), definitions.Keys.Order());
    }

    [Fact]
    public void WhenFileIsUnchangedOnReload_ThenTheSameInstanceIsReturned()
    {
        // Arrange
        File.WriteAllText(Path.Combine(_directory, "custom.json"), """
            { "name": "custom", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }
            """);
        var directory = new SunSpecBlockDefinitionDirectory();
        var first = directory.Load(_directory, NullLogger.Instance);

        // Act
        var second = directory.Load(_directory, NullLogger.Instance);

        // Assert
        Assert.Same(first["custom"], second["custom"]);
        Assert.Same(first["solaredge_battery"], second["solaredge_battery"]);
    }

    [Fact]
    public void WhenFileChangesBeforeReload_ThenANewInstanceIsReturned()
    {
        // Arrange
        var file = Path.Combine(_directory, "custom.json");
        File.WriteAllText(file, """
            { "name": "custom", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }
            """);
        var directory = new SunSpecBlockDefinitionDirectory();
        var first = directory.Load(_directory, NullLogger.Instance);
        File.WriteAllText(file, """
            { "name": "custom", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 }, { "name": "B", "type": "uint16", "size": 1 } ] } }
            """);

        // Act
        var second = directory.Load(_directory, NullLogger.Instance);

        // Assert
        Assert.NotSame(first["custom"], second["custom"]);
        Assert.Equal(2, second["custom"].Length);
    }
}
