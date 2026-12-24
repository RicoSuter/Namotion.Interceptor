using System.Reflection;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;
using HomeBlaze.Energy.Blazor.Editing.Prices;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Loads.Vehicles;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Validation;

/// <summary>Everything that an energy manager rejects must be found with the field that it belongs to.</summary>
public class DraftValidatorTests
{
    private static readonly Dictionary<string, (Action<EnergyManagerDraft> Change, EditSection Section, Func<EnergyManagerDraft, DraftItem> GetItem, string Setting, bool IsMissing)> Cases = new()
    {
        ["no grid address"] = (draft => draft.Site.GridMeters[0].Path = " ", EditSection.House, draft => draft.Site.GridMeters[0], "Path", true),
        ["grid address of a device"] = (draft => draft.Site.GridMeters[0].Path = "/Grid", EditSection.House, draft => draft.Site.GridMeters[0], "Path", false),
        ["grid address of a text"] = (draft => draft.Site.GridMeters[0].Path = "/Grid/Serial", EditSection.House, draft => draft.Site.GridMeters[0], "Path", false),
        ["grid address of an energy"] = (
            draft => draft.Site.GridMeters[0].Path = "/Grid/TotalImportedEnergy", EditSection.House, draft => draft.Site.GridMeters[0], "Path", false),
        ["grid address without history"] = (
            draft => draft.Site.GridMeters[0].Path = "/Grid/UnrecordedPower", EditSection.House, draft => draft.Site.GridMeters[0], "Path", false),
        ["meter used twice"] = (
            draft => draft.Site.ProductionMeters[0].Path = "/Grid/MeasuredPower", EditSection.House, draft => draft.Site.ProductionMeters[0], "Path", false),
        ["missing meter used twice"] = (
            draft => draft.Site.ProductionMeters[0].Path = draft.Site.GridMeters[0].Path = "/Gone/Power",
            EditSection.House, draft => draft.Site.ProductionMeters[0], "Path", false),
        ["level instead of power"] = (
            draft => draft.Site.Batteries[0].PowerPath = "/Sensor/BatteryLevel", EditSection.House, draft => draft.Site.Batteries[0], "PowerPath", false),
        ["power instead of level"] = (
            draft => draft.Site.Batteries[0].LevelPath = "/Wallbox/ChargingPower", EditSection.House, draft => draft.Site.Batteries[0], "LevelPath", false),
        ["no capacity"] = (draft => draft.Site.Batteries[0].Capacity = null, EditSection.House, draft => draft.Site.Batteries[0], "Capacity", true),
        ["capacity of zero"] = (draft => draft.Site.Batteries[0].Capacity = 0m, EditSection.House, draft => draft.Site.Batteries[0], "Capacity", false),
        ["no charge power"] = (draft => draft.Site.Batteries[0].MaximumChargePower = null, EditSection.House, draft => draft.Site.Batteries[0], "MaximumChargePower", true),
        ["negative charge power"] = (
            draft => draft.Site.Batteries[0].MaximumChargePower = -1m, EditSection.House, draft => draft.Site.Batteries[0], "MaximumChargePower", false),
        ["no discharge power"] = (
            draft => draft.Site.Batteries[0].MaximumDischargePower = null, EditSection.House, draft => draft.Site.Batteries[0], "MaximumDischargePower", true),
        ["reserve"] = (draft => draft.Site.Batteries[0].ReserveLevel = 10m, EditSection.House, draft => draft.Site.Batteries[0], "ReserveLevel", false),
        ["efficiency"] = (draft => draft.Site.Batteries[0].RoundTripEfficiency = 0m, EditSection.House, draft => draft.Site.Batteries[0], "RoundTripEfficiency", false),
        ["priority level"] = (draft => draft.Site.PriorityLevel = 40m, EditSection.House, draft => draft.Site, "PriorityLevel", false),
        ["buffer level"] = (draft => draft.Site.BufferLevel = -0.1m, EditSection.House, draft => draft.Site, "BufferLevel", false),
        ["buffer below reserve"] = (
            draft => (draft.Site.Batteries[0].ReserveLevel, draft.Site.BufferStartLevel) = (0.2m, 0.2m), EditSection.House, draft => draft.Site, "BufferStartLevel", false),
        ["residual power"] = (draft => draft.Site.ResidualPower = -1m, EditSection.House, draft => draft.Site, "ResidualPower", false),
        ["voltage"] = (draft => draft.Site.Voltage = 400m, EditSection.House, draft => draft.Site, "Voltage", false),
        ["no wallbox"] = (draft => draft.Loads.Clear(), EditSection.Wallboxes, draft => draft, "Loads", true),
        ["no wallbox address"] = (draft => draft.Loads[0].ChargerPath = null, EditSection.Wallboxes, draft => draft.Loads[0], "ChargerPath", true),
        ["no charger"] = (draft => draft.Loads[0].ChargerPath = "/Grid", EditSection.Wallboxes, draft => draft.Loads[0], "ChargerPath", false),
        ["wallbox used twice"] = (
            draft => draft.Loads.Add(new ChargerLoadDraft("Second") { ChargerPath = "/Wallbox" }),
            EditSection.Wallboxes, draft => draft.Loads[1], "ChargerPath", false),
        ["no name"] = (draft => draft.Loads[0].Name = " ", EditSection.Wallboxes, draft => draft.Loads[0], "Name", true),
        ["name used twice"] = (
            draft => draft.Loads.Add(new ChargerLoadDraft("Car") { ChargerPath = "/Other" }), EditSection.Wallboxes, draft => draft.Loads[1], "Name", false),
        ["name that breaks the address"] = (draft => draft.Loads[0].Name = "Garage/left", EditSection.Wallboxes, draft => draft.Loads[0], "Name", false),
        ["mode"] = (draft => draft.Loads[0].Mode = (FlexibleLoadMode)99, EditSection.Wallboxes, draft => draft.Loads[0], "Mode", false),
        ["without surplus"] = (draft => draft.Loads[0].WhenNoSurplus = (WhenNoSurplus)99, EditSection.Wallboxes, draft => draft.Loads[0], "WhenNoSurplus", false),
        ["allowance"] = (draft => draft.Loads[0].Allowance = -1m, EditSection.Wallboxes, draft => draft.Loads[0], "Allowance", false),
        ["phases"] = (draft => draft.Loads[0].Phases = 2, EditSection.Wallboxes, draft => draft.Loads[0], "Phases", false),
        ["current"] = (draft => draft.Loads[0].MaximumCurrent = 5.5m, EditSection.Wallboxes, draft => draft.Loads[0], "MaximumCurrent", false),
        ["reporting delay"] = (
            draft => draft.Loads[0].ReportingDelay = TimeSpan.FromHours(2), EditSection.Wallboxes, draft => draft.Loads[0], "ReportingDelay", false),
        ["unknown cable"] = (draft => draft.Loads[0].UnknownCircuit = "Garage", EditSection.Wallboxes, draft => draft.Loads[0], "Circuit", false),
        ["own waiting time"] = (
            draft => (draft.Loads[0].HasOwnTiming, draft.Loads[0].Timing.StopDelay) = (true, TimeSpan.FromMinutes(-1)),
            EditSection.Wallboxes, draft => draft.Loads[0].Timing, "StopDelay", false),
        ["no car"] = (AddVehicle(vehicle => vehicle.VehiclePath = null), EditSection.Wallboxes, GetVehicle, "VehiclePath", true),
        ["no car at the address"] = (AddVehicle(vehicle => vehicle.VehiclePath = "/Grid"), EditSection.Wallboxes, GetVehicle, "VehiclePath", false),
        ["car used twice"] = (
            AddVehicle(_ => { }, vehicle => vehicle.Name = "Second"), EditSection.Wallboxes, draft => draft.Loads[0].Vehicles[1], "VehiclePath", false),
        ["no size of the car battery"] = (AddVehicle(vehicle => vehicle.Capacity = null), EditSection.Wallboxes, GetVehicle, "Capacity", true),
        ["size of the car battery"] = (AddVehicle(vehicle => vehicle.Capacity = 0m), EditSection.Wallboxes, GetVehicle, "Capacity", false),
        ["size of the car battery that is too large"] = (
            AddVehicle(vehicle => vehicle.Capacity = decimal.MaxValue), EditSection.Wallboxes, GetVehicle, "Capacity", false),
        ["minimum level"] = (AddVehicle(vehicle => vehicle.MinimumLevel = 30m), EditSection.Wallboxes, GetVehicle, "MinimumLevel", false),
        ["losses of the car"] = (AddVehicle(vehicle => vehicle.Efficiency = 0m), EditSection.Wallboxes, GetVehicle, "Efficiency", false),
        ["no name of the car"] = (AddVehicle(vehicle => vehicle.Name = ""), EditSection.Wallboxes, GetVehicle, "Name", true),
        ["name of the car that breaks the address"] = (AddVehicle(vehicle => vehicle.Name = "50%"), EditSection.Wallboxes, GetVehicle, "Name", false),
        ["name of the car used twice"] = (
            AddVehicle(_ => { }, vehicle => vehicle.VehiclePath = "/Other"), EditSection.Wallboxes, draft => draft.Loads[0].Vehicles[1], "Name", false),
        ["unknown level"] = (draft => draft.Loads[0].WhenUnknown = (WhenUnknown)99, EditSection.Wallboxes, draft => draft.Loads[0], "WhenUnknown", false),
        ["waiting time"] = (draft => draft.Timing.StartDelay = TimeSpan.FromDays(2), EditSection.WaitingTimes, draft => draft.Timing, "StartDelay", false),
        ["currency"] = (draft => draft.Tariff.Currency = "€", EditSection.Prices, draft => draft.Tariff, "Currency", false),
        ["no import price"] = (draft => draft.Tariff.ImportPrice = null, EditSection.Prices, draft => draft.Tariff, "ImportPrice", true),
        ["no export price"] = (draft => draft.Tariff.ExportPrice = null, EditSection.Prices, draft => draft.Tariff, "ExportPrice", true),
        ["first day"] = (
            draft => draft.Tariff.Periods.Add(new PeriodDraft { FromMonth = 6, FromDay = 31 }), EditSection.Prices, draft => draft.Tariff.Periods[0], "FromDay", false),
        ["last day"] = (
            draft => draft.Tariff.Periods.Add(new PeriodDraft { ToMonth = 13 }), EditSection.Prices, draft => draft.Tariff.Periods[0], "ToDay", false),
        ["no price of a time outside the periods"] = (
            draft => draft.Tariff.Windows.Add(CreateWindow(22, 6, price: null)), EditSection.Prices, draft => draft.Tariff.Windows[0], "ImportPrice", true),
        ["overlapping times outside the periods"] = (
            draft => draft.Tariff.Windows.AddRange([CreateWindow(19, 6), CreateWindow(5, 8)]), EditSection.Prices, draft => draft.Tariff.Windows[1], "From", false),
        ["no price of a time"] = (AddWindows(CreateWindow(22, 6, price: null)), EditSection.Prices, GetWindow, "ImportPrice", true),
        ["time without days"] = (
            AddWindows(new WindowDraft(new TimeOnly(22, 0), new TimeOnly(6, 0), days: 0) { ImportPrice = 0.2m }), EditSection.Prices, GetWindow, "Days", false),
        ["time of zero length"] = (AddWindows(CreateWindow(7, 7)), EditSection.Prices, GetWindow, "From", false),
        ["overlapping times"] = (
            AddWindows(CreateWindow(19, 6), CreateWindow(5, 8)), EditSection.Prices, draft => draft.Tariff.Periods[0].Windows[1], "From", false),
        ["cable without a name"] = (draft => draft.Circuits.Add(new CircuitDraft("")), EditSection.Cables, draft => draft.Circuits[0], "Name", true),
        ["cable name used twice"] = (
            draft => draft.Circuits.AddRange([new CircuitDraft("A"), new CircuitDraft("A")]), EditSection.Cables, draft => draft.Circuits[1], "Name", false),
        ["cable name that breaks the address"] = (
            draft => draft.Circuits.Add(new CircuitDraft("Garage [1]")), EditSection.Cables, draft => draft.Circuits[0], "Name", false),
        ["capacity that is too large"] = (
            draft => draft.Site.Batteries[0].Capacity = decimal.MaxValue, EditSection.House, draft => draft.Site.Batteries[0], "Capacity", false),
        ["current that is too large"] = (
            draft => draft.Loads[0].MaximumCurrent = decimal.MaxValue, EditSection.Wallboxes, draft => draft.Loads[0], "MaximumCurrent", false),
        ["cable current"] = (
            draft => draft.Circuits.Add(new CircuitDraft("A") { MaximumCurrent = -1m }), EditSection.Cables, draft => draft.Circuits[0], "MaximumCurrent", false),
        ["cable power"] = (
            draft => draft.Circuits.Add(new CircuitDraft("A") { MaximumPower = -1m }), EditSection.Cables, draft => draft.Circuits[0], "MaximumPower", false),
        ["unknown larger cable"] = (
            draft => draft.Circuits.Add(new CircuitDraft("A") { UnknownParent = "B" }), EditSection.Cables, draft => draft.Circuits[0], "Parent", false)
    };

    public static TheoryData<string> CaseNames => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void WhenSomethingIsWrong_ThenTheProblemIsAtItsFieldAndTheManagerRejectsIt(string name)
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        var draft = EnergyManagerDraft.From(installation.Manager);
        var (change, section, getItem, setting, isMissing) = Cases[name];
        change(draft);

        // Act
        var problems = installation.Validate(draft);

        // Assert
        var problem = Assert.Single(problems);
        Assert.Equal((section, getItem(draft), setting, isMissing), (problem.Section, problem.Item, problem.Setting, problem.IsMissing));
        Assert.NotEmpty(problem.Text);
        Assert.NotNull(getItem(draft).GetType().GetProperty(setting, BindingFlags.Instance | BindingFlags.NonPublic));
        Assert.True(IsRejected(installation, draft));
    }

    [Fact]
    public void WhenEverythingIsConfigured_ThenThereIsNoProblem()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        var draft = EnergyManagerDraft.From(installation.Manager);
        AddWindows(CreateWindow(22, 6), CreateWindow(6, 22))(draft);

        // Act
        var problems = installation.Validate(draft);

        // Assert
        Assert.Empty(problems);
        Assert.Null(installation.Editor.FindError(draft.ApplyTo));
    }

    [Fact]
    public void WhenAPriceIsTooLargeToCalculateWith_ThenItIsAProblemAlsoInAPeriod()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        var draft = EnergyManagerDraft.From(installation.Manager);
        draft.Tariff.ImportPrice = decimal.MaxValue;
        draft.Tariff.Periods.Add(new PeriodDraft { ImportPrice = decimal.MaxValue, ExportPrice = decimal.MinValue });

        // Act
        var problems = installation.Validate(draft);

        // Assert
        Assert.Equal(["ImportPrice", "ImportPrice", "ExportPrice"], problems.Select(problem => problem.Setting));
        Assert.All(problems, problem => Assert.Equal("This number is too large.", problem.Text));
    }

    [Theory]
    [InlineData("10/1 3/31", "4/1 9/30", "")]
    [InlineData("10/1 3/31", "3/31 9/30", "first ToDay, second FromDay")]
    [InlineData("10/1 3/31", "4/1 10/1", "first FromDay, second ToDay")]
    [InlineData("10/1 3/31", "12/24 1/6", "second FromDay, second ToDay")]
    [InlineData("4/1 4/30", "1/1 12/31", "first FromDay, first ToDay")]
    [InlineData("1/1 2/29", "2/29 3/31", "first ToDay, second FromDay")]
    public void WhenPeriodsOverlap_ThenTheProblemIsAtEveryDateThatIsInTheOtherOne(string firstDates, string secondDates, string expected)
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        var draft = EnergyManagerDraft.From(installation.Manager);
        var (first, second) = (CreatePeriod(firstDates), CreatePeriod(secondDates));
        first.Name = "Winter";
        draft.Tariff.Periods.AddRange([first, second]);

        // Act
        var problems = installation.Validate(draft);

        // Assert
        Assert.Equal(expected, string.Join(", ", problems.Select(problem => $"{(problem.Item == first ? "first" : "second")} {problem.Setting}")));
        Assert.Equal(problems.Count > 0, IsRejected(installation, draft));
        Assert.All(
            problems.Where(problem => problem.Item == second),
            problem => Assert.Equal($"This day is already in 'Winter' ({PriceText.GetTime(first)}). Change one of the two.", problem.Text));
    }

    [Fact]
    public void WhenTheSameCarChargesAtTwoWallboxes_ThenThatIsNoProblem()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Add("Second", new TestCharger());
        var draft = EnergyManagerDraft.From(installation.Manager);
        AddVehicle(_ => { })(draft);
        draft.Loads.Add(new ChargerLoadDraft("Second") { ChargerPath = "/Second", HasMinimumLevel = true });
        draft.Loads[1].Vehicles.Add(new VehicleDraft("Car") { VehiclePath = "/Car", Capacity = 60m });

        // Act & Assert
        Assert.Empty(installation.Validate(draft));
        Assert.Null(installation.Editor.FindError(draft.ApplyTo));
    }

    [Fact]
    public void WhenADeviceIsGone_ThenTheOtherSettingsCanStillBeSaved()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Remove("Grid");
        installation.Remove("Wallbox");
        installation.Remove("Car");
        var draft = EnergyManagerDraft.From(installation.Manager);
        AddVehicle(_ => { })(draft);

        // Act
        var problems = installation.Validate(draft);

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void WhenNothingIsConfigured_ThenTheMissingThingsAreInTheOrderOfTheDialog()
    {
        // Arrange
        var installation = new TestInstallation();

        // Act
        var problems = installation.Validate(EnergyManagerDraft.From(installation.Manager));

        // Assert
        Assert.Equal(["Grid meter", "Wallbox", "What you pay", "What you get"], problems.Select(problem => problem.Label));
        Assert.All(problems, problem => Assert.True(problem.IsMissing));
    }

    [Fact]
    public void WhenACableBranchesOffFromItself_ThenEveryCableOfTheLoopHasAProblem()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        var draft = EnergyManagerDraft.From(installation.Manager);
        var (first, second) = (new CircuitDraft("A"), new CircuitDraft("B"));
        (first.Parent, second.Parent) = (second, first);
        draft.Circuits.AddRange([first, second]);

        // Act
        var problems = installation.Validate(draft);

        // Assert
        Assert.Equal([first, second], problems.Select(problem => problem.Item));
        Assert.True(IsRejected(installation, draft));
    }

    // With the months and days of the first and the last day, such as "10/1 3/31".
    private static PeriodDraft CreatePeriod(string dates)
    {
        var numbers = dates.Replace(' ', '/').Split('/').Select(int.Parse).ToArray();
        return new PeriodDraft { FromMonth = numbers[0], FromDay = numbers[1], ToMonth = numbers[2], ToDay = numbers[3] };
    }

    // Two entries with one name cannot even be written.
    private static bool IsRejected(TestInstallation installation, EnergyManagerDraft draft)
    {
        try
        {
            return installation.Editor.FindError(draft.ApplyTo) is not null;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static WindowDraft CreateWindow(int from, int to, decimal? price = 0.2m) => new(new TimeOnly(from, 0), new TimeOnly(to, 0)) { ImportPrice = price };

    private static Action<EnergyManagerDraft> AddWindows(params WindowDraft[] windows) => draft =>
    {
        var period = new PeriodDraft();
        period.Windows.AddRange(windows.Select(window => window.Copy()));
        draft.Tariff.Periods.Add(period);
    };

    private static Action<EnergyManagerDraft> AddVehicle(params Action<VehicleDraft>[] changes) => draft =>
    {
        draft.Loads[0].HasMinimumLevel = true;
        foreach (var change in changes)
        {
            var vehicle = new VehicleDraft("Car") { VehiclePath = "/Car", Capacity = 60m };
            change(vehicle);
            draft.Loads[0].Vehicles.Add(vehicle);
        }
    };

    private static DraftItem GetVehicle(EnergyManagerDraft draft) => draft.Loads[0].Vehicles[0];

    private static DraftItem GetWindow(EnergyManagerDraft draft) => draft.Tariff.Periods[0].Windows[0];
}
