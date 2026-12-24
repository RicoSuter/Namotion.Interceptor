using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Devices;

public class DeviceValuesTests
{
    [Theory]
    [InlineData(DeviceValueKind.GridPower, "/Grid/MeasuredPower /Solar/MeasuredPower /Battery/Power")]
    [InlineData(DeviceValueKind.SolarPower, "/Grid/MeasuredPower /Solar/MeasuredPower /Battery/Power")]
    [InlineData(DeviceValueKind.BatteryPower, "/Battery/Power /Grid/MeasuredPower /Solar/MeasuredPower")]
    [InlineData(DeviceValueKind.BatteryLevel, "/Battery/BatteryLevel /Sensor/BatteryLevel")]
    [InlineData(DeviceValueKind.Charger, "/Wallbox")]
    public void WhenAKindIsFound_ThenOnlyFittingValuesAreOfferedAndTheBestOnesComeFirst(DeviceValueKind kind, string paths)
    {
        // Arrange
        var installation = new TestInstallation();

        // Act
        var values = installation.Values.Find(kind).Where(value => value.Rank < DeviceValue.OnlyWhenSearchedRank);

        // Assert
        Assert.Equal(paths.Split(' '), values.Select(value => value.Path));
    }

    [Fact]
    public void WhenTheEnergyManagerIsJustBeingCreated_ThenTheDevicesAreFoundAsWell()
    {
        // Arrange: it belongs to nothing until the dialog is confirmed.
        var installation = new TestInstallation();
        var values = new DeviceValues(installation.CreateManager(), installation.Resolver, installation.Time);

        // Act
        var chargers = values.Find(DeviceValueKind.Charger);

        // Assert
        Assert.Equal("/Wallbox", Assert.Single(chargers).Path);
        Assert.Equal(1200m, values.Read("/Grid/MeasuredPower").Value);
    }

    [Fact]
    public void WhenAValueCannotBeMeant_ThenNotEvenASearchOffersIt()
    {
        // Arrange
        var installation = new TestInstallation();
        (installation.Grid.RatedPower, installation.Grid.EvictedCount, installation.Grid.Reading) = (17000m, 0, 55);

        // Act
        var paths = new[] { DeviceValueKind.GridPower, DeviceValueKind.SolarPower, DeviceValueKind.BatteryPower, DeviceValueKind.BatteryLevel }
            .SelectMany(installation.Values.Find)
            .Select(value => value.Path)
            .ToArray();
        var levels = installation.Values.Find(DeviceValueKind.BatteryLevel).Select(value => value.Path).ToArray();

        // Assert: a limit, a counter, the power of a car, and as a level what is not from 0 to 1.
        Assert.DoesNotContain("/Grid/RatedPower", paths);
        Assert.DoesNotContain("/Grid/EvictedCount", paths);
        Assert.DoesNotContain(paths, path => path.StartsWith("/Wallbox", StringComparison.Ordinal));
        Assert.DoesNotContain("/Grid/Reading", levels);
    }

    [Fact]
    public void WhenNothingIsKnownAboutAValue_ThenOnlyASearchOffersIt()
    {
        // Arrange
        var installation = new TestInstallation();

        // Act
        var hidden = installation.Values.Find(DeviceValueKind.BatteryLevel).Where(value => value.Rank >= DeviceValue.OnlyWhenSearchedRank);

        // Assert: a number without a unit and a percentage that is no battery.
        Assert.Contains(hidden, value => value.Path == "/Grid/Reading");
        Assert.Contains(hidden, value => value.Path == "/Sensor/Humidity");
        Assert.DoesNotContain(hidden, value => value.Path is "/Grid/Serial" or "/Grid/UnrecordedPower" or "/Grid/MeasuredPower");
    }

    [Fact]
    public void WhenAnotherEnergyManagerCalculatesPowers_ThenTheyAreNotOffered()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();

        // Act
        var values = installation.Values.Find(DeviceValueKind.GridPower);

        // Assert
        Assert.DoesNotContain(values, value => value.Path.StartsWith("/Energy", StringComparison.Ordinal));
    }

    [Fact]
    public void WhenAValueBelongsToAPartOfADevice_ThenItsNameHasBoth()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Add("House", new TestHouse { Title = "My house", Meter = new TestMeter { Title = "Main meter" } });
        installation.Add("Untitled", new TestHouse { Meter = new TestMeter() });

        // Act
        var values = installation.Values;

        // Assert
        Assert.Equal("Main meter (My house), measured power", values.GetName(DeviceValueKind.GridPower, "/House/Meter/MeasuredPower"));
        Assert.Equal("Grid, measured power", values.GetName(DeviceValueKind.GridPower, "/Grid/MeasuredPower"));
        Assert.Equal("/Untitled/Meter/MeasuredPower, measured power", values.GetName(DeviceValueKind.GridPower, "/Untitled/Meter/MeasuredPower"));
        Assert.Equal("/Gone/Power", values.GetName(DeviceValueKind.GridPower, "/Gone/Power"));
        Assert.Equal("Wallbox", values.GetName(DeviceValueKind.Charger, "/Wallbox"));
    }
}
