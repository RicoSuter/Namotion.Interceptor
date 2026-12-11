using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.SunSpec.Blocks.Definitions;
using Namotion.Devices.SunSpec.Definitions;
using Namotion.Devices.SunSpec.Tests.Testing;

namespace Namotion.Devices.SunSpec.Tests.Blocks;

public sealed class SunSpecBlockDefinitionDirectoryTests : IDisposable
{
    private readonly TemporaryDefinitionsFolder _folder = new();

    private string BlocksDirectory => _folder.BlocksDirectory;

    public void Dispose() => _folder.Dispose();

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
        File.WriteAllText(Path.Combine(BlocksDirectory, "override.json"), """
            { "name": "solaredge_battery", "label": "Fixed", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }
            """);

        // Act
        var definitions = new SunSpecBlockDefinitionDirectory().Load(BlocksDirectory, NullLogger.Instance, out var error);

        // Assert
        Assert.Equal("Fixed", definitions["solaredge_battery"].Label);
        Assert.Null(error);
    }

    [Fact]
    public void WhenUserFileIsInvalid_ThenItIsIgnoredAndNamedInTheError()
    {
        // Arrange
        File.WriteAllText(Path.Combine(BlocksDirectory, "broken.json"), "{ not json");

        // Act
        var definitions = new SunSpecBlockDefinitionDirectory().Load(BlocksDirectory, NullLogger.Instance, out var error);

        // Assert
        Assert.True(definitions.ContainsKey("solaredge_battery"));
        Assert.NotNull(error);
        Assert.StartsWith("Block definition file broken.json is invalid: ", error);
    }

    [Fact]
    public void WhenUserFileHasAnUnknownMember_ThenItIsIgnoredAndTheMemberIsNamedInTheError()
    {
        // Arrange
        File.WriteAllText(Path.Combine(BlocksDirectory, "typo.json"), """
            { "name": "solaredge_battery", "adresses": [ 57600 ], "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }
            """);

        // Act
        var definitions = new SunSpecBlockDefinitionDirectory().Load(BlocksDirectory, NullLogger.Instance, out var error);

        // Assert
        Assert.Same(SunSpecBlockDefinitions.GetBuiltIn()["solaredge_battery"], definitions["solaredge_battery"]);
        Assert.NotNull(error);
        Assert.StartsWith("Block definition file typo.json is invalid: ", error);
        Assert.Contains("'adresses'", error);
    }

    [Fact]
    public void WhenTwoFilesDefineTheSameBlock_ThenTheSecondIsIgnoredAndNamedInTheError()
    {
        // Arrange
        File.WriteAllText(Path.Combine(BlocksDirectory, "a.json"), """
            { "name": "custom", "label": "First", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }
            """);
        File.WriteAllText(Path.Combine(BlocksDirectory, "b.json"), """
            { "name": "custom", "label": "Second", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }
            """);

        // Act
        var definitions = new SunSpecBlockDefinitionDirectory().Load(BlocksDirectory, NullLogger.Instance, out var error);

        // Assert
        Assert.Equal("First", definitions["custom"].Label);
        Assert.Equal("Block definition file b.json defines block custom, which another file already defines", error);
    }

    [Fact]
    public void WhenFolderIsMissing_ThenOnlyBuiltInsAreLoaded()
    {
        // Act
        var definitions = new SunSpecBlockDefinitionDirectory().Load(Path.Combine(BlocksDirectory, "missing"), NullLogger.Instance, out var error);

        // Assert
        Assert.Equal(SunSpecBlockDefinitions.GetBuiltIn().Keys.Order(), definitions.Keys.Order());
        Assert.Null(error);
    }

    [Fact]
    public void WhenFileIsUnchangedOnReload_ThenTheSameInstanceIsReturned()
    {
        // Arrange
        File.WriteAllText(Path.Combine(BlocksDirectory, "custom.json"), """
            { "name": "custom", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }
            """);
        var directory = new SunSpecBlockDefinitionDirectory();
        var first = directory.Load(BlocksDirectory, NullLogger.Instance, out _);

        // Act
        var second = directory.Load(BlocksDirectory, NullLogger.Instance, out _);

        // Assert
        Assert.Same(first["custom"], second["custom"]);
        Assert.Same(first["solaredge_battery"], second["solaredge_battery"]);
    }

    [Fact]
    public void WhenFileChangesBeforeReload_ThenANewInstanceIsReturned()
    {
        // Arrange
        var file = Path.Combine(BlocksDirectory, "custom.json");
        File.WriteAllText(file, """
            { "name": "custom", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }
            """);
        var directory = new SunSpecBlockDefinitionDirectory();
        var first = directory.Load(BlocksDirectory, NullLogger.Instance, out _);
        File.WriteAllText(file, """
            { "name": "custom", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 }, { "name": "B", "type": "uint16", "size": 1 } ] } }
            """);

        // Act
        var second = directory.Load(BlocksDirectory, NullLogger.Instance, out _);

        // Assert
        Assert.NotSame(first["custom"], second["custom"]);
        Assert.Equal(2, second["custom"].Length);
    }
}
