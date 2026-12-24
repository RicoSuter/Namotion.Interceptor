using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Cables;

/// <summary>The section "Shared cables" of the dialog.</summary>
public class CableSettingsTests
{
    [Theory]
    [InlineData(3, null, "The number on its fuse. 20 A, about 13.8 kW with three phases. Empty: no limit.")]
    [InlineData(1, null, "The number on its fuse. 20 A, about 4.6 kW with one phase. Empty: no limit.")]
    [InlineData(3, 1, "The number on its fuse. 20 A, about 4.6 kW with one phase. Empty: no limit.")]
    public async Task WhenAWallboxIsOnTheCable_ThenThePowerIsForItsPhases(int setting, int? reported, string expected)
    {
        // Arrange: what the wallbox reports wins, as in the calculation.
        var installation = CreateInstallation();
        installation.Wallbox.ChargingPhases = reported;
        AddWallbox(installation, "Car", "/Wallbox", setting);

        // Act
        await using var host = new EditorTestHost(installation);

        // Assert
        Assert.Contains(expected, host.GetHelpTexts());
    }

    [Fact]
    public async Task WhenNothingOrDifferentWallboxesAreOnTheCable_ThenNoPowerIsNamed()
    {
        // Arrange
        const string expected = "The number on its fuse. Empty: no limit.";
        var installation = CreateInstallation();
        installation.Add("Second", new TestCharger());
        var different = CreateInstallation();
        different.Add("Second", new TestCharger());
        AddWallbox(different, "Car", "/Wallbox", phases: 3);
        AddWallbox(different, "Second", "/Second", phases: 1);

        // Act
        string[] withoutWallbox;
        await using (var host = new EditorTestHost(installation))
        {
            withoutWallbox = host.GetHelpTexts();
        }

        await using var other = new EditorTestHost(different);

        // Assert
        Assert.Contains(expected, withoutWallbox);
        Assert.Contains(expected, other.GetHelpTexts());
    }

    private static TestInstallation CreateInstallation()
    {
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["Garage"] = new() { MaximumCurrent = 20m } };
        return installation;
    }

    private static void AddWallbox(TestInstallation installation, string name, string path, int phases) =>
        installation.Manager.Loads = new Dictionary<string, FlexibleLoadAdapter>(installation.Manager.Loads)
        {
            [name] = new ChargerLoad { ChargerPath = path, Phases = phases, Circuit = "Garage" }
        };
}
