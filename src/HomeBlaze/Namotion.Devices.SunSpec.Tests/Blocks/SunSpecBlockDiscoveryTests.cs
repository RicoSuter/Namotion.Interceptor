using System.Text;
using Namotion.Devices.SunSpec.Blocks;
using Namotion.Devices.SunSpec.Blocks.Definitions;

namespace Namotion.Devices.SunSpec.Tests.Blocks;

public class SunSpecBlockDiscoveryTests
{
    private static readonly IReadOnlyDictionary<string, SunSpecBlockDefinition> Definitions = SunSpecBlockDefinitions.GetBuiltIn();

    private static readonly SunSpecBlockConfiguration Battery1 = new() { Name = "Battery1", Definition = "solaredge_battery", Address = 57600, UnitId = 1 };
    private static readonly SunSpecBlockConfiguration Battery2 = new() { Name = "Battery2", Definition = "solaredge_battery", Address = 57856, UnitId = 1 };

    private static Dictionary<(byte UnitId, string Name), SunSpecBlockState> CreateStates() => new()
    {
        [(1, "Battery1")] = SunSpecBlockState.NotAnswered,
        [(1, "Battery2")] = SunSpecBlockState.Rejected
    };

    [Fact]
    public void WhenNothingChanges_ThenTheStatesAreKept()
    {
        // Arrange
        var states = CreateStates();

        // Act
        var kept = SunSpecBlockDiscovery.KeepUnchangedStates(states, [Battery1, Battery2], Definitions, [Battery1 with { }, Battery2 with { }], Definitions);

        // Assert
        Assert.Same(states, kept);
    }

    [Fact]
    public void WhenOneBlockChanges_ThenOnlyItsStateIsDropped()
    {
        // Act
        var kept = SunSpecBlockDiscovery.KeepUnchangedStates(CreateStates(), [Battery1, Battery2], Definitions, [Battery1, Battery2 with { Address = 58000 }], Definitions);

        // Assert
        var state = Assert.Single(kept);
        Assert.Equal(((byte)1, "Battery1"), state.Key);
        Assert.Equal(SunSpecBlockState.NotAnswered, state.Value);
    }

    [Fact]
    public void WhenBlockIsRemoved_ThenItsStateIsDropped()
    {
        // Act
        var kept = SunSpecBlockDiscovery.KeepUnchangedStates(CreateStates(), [Battery1, Battery2], Definitions, [Battery2], Definitions);

        // Assert
        Assert.Equal(((byte)1, "Battery2"), Assert.Single(kept).Key);
    }

    [Fact]
    public void WhenTheDefinitionOfABlockChanges_ThenItsStateIsDropped()
    {
        // Arrange
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("""
            { "name": "solaredge_battery", "group": { "name": "x", "points": [ { "name": "A", "type": "uint16", "size": 1 } ] } }
            """));
        var changed = new Dictionary<string, SunSpecBlockDefinition> { ["solaredge_battery"] = SunSpecBlockDefinitions.Parse(stream) };

        // Act
        var kept = SunSpecBlockDiscovery.KeepUnchangedStates(CreateStates(), [Battery1, Battery2], Definitions, [Battery1, Battery2], changed);

        // Assert
        Assert.Empty(kept);
    }
}
