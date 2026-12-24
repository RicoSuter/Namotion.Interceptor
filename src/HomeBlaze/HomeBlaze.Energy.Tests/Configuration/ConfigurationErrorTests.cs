using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Configuration;

/// <summary>
/// An editor asks a manager whether it would accept other settings, so that it never saves something the manager rejects.
/// </summary>
public class ConfigurationErrorTests
{
    [Fact]
    public async Task WhenSettingsAreInvalid_ThenTheErrorIsThatOfTheStatusAndTheManagerKeepsItsOwn()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = await host.StartAsync();

        // Act
        var error = host.CreateEditor(manager).FindError(candidate =>
        {
            Configure(candidate, host.CreateManager());
            candidate.Tariff.ImportPrice = null;
        });

        // Assert
        Assert.Equal("Tariff: ImportPrice is missing.", error);
        Assert.Equal((0.3m, ServiceStatus.Running), (manager.Tariff.ImportPrice, manager.Status));
    }

    [Theory]
    [InlineData("/Grid/Power")]
    [InlineData("/Offline/Power")]
    [InlineData("../Grid/Power")] // Relative to the manager that asks, because the other one is nowhere.
    public async Task WhenSettingsAreValid_ThenThereIsNoErrorAlsoWhileADeviceIsMissing(string gridPath)
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = await host.StartAsync();

        // Act
        var error = host.CreateEditor(manager).FindError(candidate =>
        {
            Configure(candidate, host.CreateManager());
            candidate.Site.GridMeters[0].Path = gridPath;
        });

        // Assert
        Assert.Null(error);
    }

    [Fact]
    public async Task WhenARelativePathLeadsToTheWrongValue_ThenItIsFoundFromTheManagerThatAsks()
    {
        // Arrange
        await using var host = new EnergyTestHost();
        var manager = await host.StartAsync();

        // Act
        var error = host.CreateEditor(manager).FindError(candidate =>
        {
            Configure(candidate, host.CreateManager());
            candidate.Site.GridMeters[0].Path = "../Grid/PowerInKilowatts";
        });

        // Assert
        Assert.Equal("Grid meter 1: Path '../Grid/PowerInKilowatts' has the unit Kilowatt instead of Watt.", error);
    }

    private static void Configure(EnergyManager manager, EnergyManager settings) =>
        (manager.Site, manager.Loads, manager.Tariff) = (settings.Site, settings.Loads, settings.Tariff);
}
