using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing.Graph;
using HomeBlaze.Energy.Tests.Testing.Live;
using HomeBlaze.Virtual;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Energy.Tests.Site.Reading;

/// <summary>
/// The age of values that are calculated from the values of devices.
/// </summary>
public class CalculatedValueTests
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private readonly PolledDevice _first = new();
    private readonly PolledDevice _second = new();

    [Fact]
    public async Task WhenAFullBatteryIsReadThroughAVirtualSubject_ThenItStaysKnown()
    {
        // Arrange: its values do not change, and only its device knows that it is alive.
        await using var site = CreateVirtualSite();
        site.Write(() =>
        {
            _first.Meter.Power = -3000m;
            (_first.Meter.BatteryPower, _first.Meter.BatteryLevel) = (0m, 1m);
        });

        // Act
        var alive = site.ReadSiteFor(Hour, () => _first.LastUpdated = site.Now);
        var silent = site.ReadSiteFor(TimeSpan.FromMinutes(3.5));

        // Assert
        Assert.Equal(new SiteReading(-3000m, 0m, 1m), alive.Reading);
        Assert.Equal(
            "Battery 1 ('/Virtual/Level') has reported nothing for more than 3 minutes.", silent.Missing[1].Message);
    }

    [Fact]
    public async Task WhenOneOfTwoMetersInASumIsSilent_ThenTheSumIsMissing()
    {
        // Arrange
        await using var site = CreateVirtualSite(gridPath: "/Virtual/Sum");
        site.Write(() => (_first.Meter.Power, _second.Meter.Power) = (1000m, 500m));
        var alive = site.ReadSiteFor(Hour, () => (_first.LastUpdated, _second.LastUpdated) = (site.Now, site.Now));

        // Act: the sum still changes with the other one.
        var silent = site.ReadSiteFor(TimeSpan.FromMinutes(3.5), () => site.Write(() =>
        {
            _first.Meter.Power += 1m;
            _first.LastUpdated = site.Now;
        }));

        // Assert
        Assert.Equal(1500m, alive.Reading?.GridPower);
        Assert.Equal("Grid meter 1 ('/Virtual/Sum') has reported nothing for more than 3 minutes.", Assert.Single(silent.Missing).Message);
    }

    [Theory]
    [InlineData("/First/Meter/Power * /First/Meter/BatteryLevel", "has reported nothing for more than 3 minutes")]
    [InlineData("/Meter/Power * /Meter/BatteryLevel", "has not changed for more than 3 minutes, and its device does not say when it was last read")]
    public async Task WhenOnlyOneValueOfADeviceChanges_ThenTheNewestOneCounts(string expression, string problem)
    {
        // Arrange: a raw value with a factor that never changes.
        var meter = new TestMeter();
        await using var site = CreateVirtualSite(gridPath: "/Virtual/Scaled");
        site.Add("Meter", meter);
        site.AddVirtual("Virtual", new Dictionary<string, VirtualProperty> { ["Scaled"] = Bind("/First/Meter/Power") with { Path = null, Expression = expression } });
        site.Write(() =>
        {
            (_first.Meter.Power, _first.Meter.BatteryLevel) = (1000m, 1m);
            (meter.Power, meter.BatteryLevel) = (1000m, 1m);
            _first.LastUpdated = problem.Contains("nothing") ? site.Now : null;
        });

        // Act
        var alive = site.ReadSiteFor(Hour, () => site.Write(() => (_first.Meter.Power, meter.Power) = (_first.Meter.Power + 1m, meter.Power + 1m)));
        var silent = site.ReadSiteFor(TimeSpan.FromMinutes(3.5));

        // Assert
        Assert.Equal(1120m, alive.Reading?.GridPower);
        Assert.Equal($"Grid meter 1 ('/Virtual/Scaled') {problem}.", Assert.Single(silent.Missing).Message);
    }

    [Fact]
    public async Task WhenACalculationReadsTheConnectionOfItsDevice_ThenItDoesNotGetOld()
    {
        // Arrange
        await using var site = new LiveSite(("First", _first), ("Calculated", new CalculatedMeter { Devices = [_first] }));
        site.Manager.Site = new EnergySite { GridMeters = [new PowerMeterReference { Path = "/Calculated/PowerWhileConnected" }] };
        site.Write(() => _first.Meter.Power = 1000m);

        // Act
        var result = site.ReadSiteFor(Hour, () => site.Write(() => _first.Meter.Power += 1m));

        // Assert
        Assert.Equal(1120m, result.Reading?.GridPower);
    }

    [Theory]
    [InlineData(nameof(CalculatedMeter.FirstPowerOrNothing))]
    [InlineData(nameof(CalculatedMeter.FirstPowerOrZero))]
    [InlineData(nameof(CalculatedMeter.PowerWhileConnected))]
    public async Task WhenACalculationLeavesOutADeviceWithoutConnection_ThenItIsOfflineAtOnce(string property)
    {
        // Arrange
        await using var site = CreateCalculatedSite(property);

        // Act
        site.Write(() => _first.IsConnected = false);
        var offline = site.ReadSite();
        site.Write(() => _first.IsConnected = true);
        var online = site.ReadSite();

        // Assert
        Assert.Equal($"Grid meter 1 ('/Calculated/{property}') is offline.", Assert.Single(offline.Missing).Message);
        Assert.NotNull(online.Reading);
    }

    [Theory]
    [InlineData(nameof(CalculatedMeter.FirstPowerOrNothing))]
    [InlineData(nameof(CalculatedMeter.FirstPowerOrZero))]
    [InlineData(nameof(CalculatedMeter.PowerWhileConnected))]
    public async Task WhenADeviceGetsSilentButStaysConnected_ThenACalculationThatReadsTheConnectionIsMissing(string property)
    {
        // Arrange
        await using var site = CreateCalculatedSite(property);

        // Act
        var result = site.ReadSiteFor(TimeSpan.FromMinutes(3.5), () => _second.LastUpdated = site.Now);

        // Assert
        Assert.Contains("has reported nothing for more than 3 minutes", Assert.Single(result.Missing).Message);
    }

    [Theory]
    [InlineData(nameof(TestHub.Sum), false)]
    [InlineData(nameof(TestHub.PowerWhileConnected), true)]
    public async Task WhenAHubOnlyKnowsItsConnection_ThenASilentMeterBelowItIsNoticedButNotTheConnection(string property, bool isKnown)
    {
        // Arrange
        var hub = new TestHub();
        await using var site = new LiveSite(("Hub", hub));
        site.Manager.Site = new EnergySite { GridMeters = [new PowerMeterReference { Path = $"/Hub/{property}" }] };
        site.Write(() => (hub.First.Power, hub.Second.Power) = (1000m, 500m));

        // Act
        var result = site.ReadSiteFor(TimeSpan.FromMinutes(3.5), () => site.Write(() => hub.First.Power += 1m));

        // Assert
        Assert.Equal(isKnown, result.Reading is not null);
    }

    [Fact]
    public async Task WhenOneOfTwoDevicesWithoutATimeKeepsItsValue_ThenTheSumIsMissing()
    {
        // Arrange: nothing tells whether it is alive.
        await using var site = CreateVirtualSite(gridPath: "/Virtual/Sum");
        site.Write(() => (_first.Meter.Power, _second.Meter.Power) = (1000m, 500m));

        // Act
        var result = site.ReadSiteFor(TimeSpan.FromMinutes(3.5), () => site.Write(() => _first.Meter.Power += 1m));

        // Assert
        Assert.Contains("has not changed for more than 3 minutes", Assert.Single(result.Missing).Message);
    }

    [Fact]
    public async Task WhenTheDeviceBehindAVirtualSubjectIsOffline_ThenItsValueIsToo()
    {
        // Arrange
        await using var site = CreateVirtualSite(gridPath: "/Virtual/Grid");
        site.Write(() =>
        {
            _first.Meter.Power = 1000m;
            _first.LastUpdated = site.Now;
            _first.IsConnected = false;
        });

        // Act
        var result = site.ReadSite();

        // Assert
        Assert.Equal("Grid meter 1 ('/Virtual/Grid') is offline.", Assert.Single(result.Missing).Message);
    }

    [Fact]
    public async Task WhenACalculationReadsItsSettings_ThenTheyDoNotGetOld()
    {
        // Arrange: the setting and the list of the devices never change.
        await using var site = new LiveSite(("Calculated", new CalculatedMeter { Devices = [_first, _second], Factor = 2m }));
        site.Manager.Site = new EnergySite { GridMeters = [new PowerMeterReference { Path = "/Calculated/Power" }] };
        site.Write(() => (_first.Meter.Power, _second.Meter.Power) = (1000m, 500m));

        // Act
        var result = site.ReadSiteFor(Hour, () => (_first.LastUpdated, _second.LastUpdated) = (site.Now, site.Now));

        // Assert
        Assert.Equal(3000m, result.Reading?.GridPower);
    }

    private LiveSite CreateCalculatedSite(string property)
    {
        var site = new LiveSite(("First", _first), ("Second", _second), ("Calculated", new CalculatedMeter { Devices = [_first, _second] }));
        site.Manager.Site = new EnergySite { GridMeters = [new PowerMeterReference { Path = $"/Calculated/{property}" }] };
        site.Write(() =>
        {
            (_first.Meter.Power, _second.Meter.Power) = (1000m, 500m);
            (_first.LastUpdated, _second.LastUpdated) = (site.Now, site.Now);
        });
        return site;
    }

    // The grid meter is the one of the first device unless a path is given, then there is no battery.
    private LiveSite CreateVirtualSite(string? gridPath = null)
    {
        var site = new LiveSite(("First", _first), ("Second", _second));
        site.AddVirtual("Virtual", new Dictionary<string, VirtualProperty>
        {
            ["Grid"] = Bind("/First/Meter/Power"),
            ["Sum"] = Bind("/First/Meter/Power") with { Path = null, Expression = "/First/Meter/Power + /Second/Meter/Power" },
            ["BatteryPower"] = Bind("/First/Meter/BatteryPower"),
            ["Level"] = Bind("/First/Meter/BatteryLevel", StateUnit.Percent)
        });
        site.Manager.Site = new EnergySite
        {
            GridMeters = [new PowerMeterReference { Path = gridPath ?? "/Virtual/Grid" }],
            Batteries = gridPath is not null ? [] : [new BatteryReference { PowerPath = "/Virtual/BatteryPower", LevelPath = "/Virtual/Level", Capacity = 10m }]
        };
        return site;
    }

    private static VirtualProperty Bind(string path, StateUnit unit = StateUnit.Watt) =>
        new() { Path = path, DataType = VirtualDataType.Number, State = new VirtualState { Unit = unit } };
}
