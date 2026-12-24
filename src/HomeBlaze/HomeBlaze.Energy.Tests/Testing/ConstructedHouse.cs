using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Loads.Vehicles.Levels;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.RealManager;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Simulation.Recording.Steps;
using HomeBlaze.Energy.Simulation.Recording.Vehicles;
using HomeBlaze.Energy.Simulation.Vehicles;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// A recorded house whose values are given by hand, with times in hours since its start. The chargers are three-phase with 16 A, so they offer
/// 4140 W to 11040 W in steps of 690 W. The grid meter shows what the other values leave.
/// </summary>
internal sealed class ConstructedHouse
{
    public const decimal ImportPrice = 0.30m;
    public const decimal ExportPrice = 0.10m;

    public static readonly TimeSpan Step = TimeSpan.FromSeconds(30);

    private readonly double[] _pvPower;
    private readonly double[] _baseLoad;
    private readonly double[] _batteryPower;
    private readonly double[] _batteryLevel;
    private readonly double[][] _chargingPower;
    private readonly double[] _isControlling;
    private readonly LoadControlValues[] _control;
    private readonly List<ChargingSession> _sessions = [];

    /// <param name="hours">The length of the recording.</param>
    /// <param name="chargerCount">The number of chargers, with the identifiers "Car 1", "Car 2" and so on.</param>
    public ConstructedHouse(double hours, int chargerCount = 1)
    {
        var count = GetIndex(hours);
        (_pvPower, _baseLoad, _batteryPower, _batteryLevel) = (new double[count], new double[count], new double[count], new double[count]);
        _chargingPower = [.. Enumerable.Range(0, chargerCount).Select(_ => new double[count])];
        _isControlling = CreateUnknown(count);
        _control = [.. Enumerable.Range(0, chargerCount).Select(_ => CreateControl(count))];
        Options = new SimulationOptions(
            new SiteOptions(),
            Battery: null,
            [.. Enumerable.Range(1, chargerCount).Select(number => SimulatedLoad.Create(CreateCharger(number), phases: 3, maximumCurrent: 16m, EnergySite.DefaultVoltage))],
            Circuits: [],
            CreateTariff(ImportPrice, ExportPrice),
            TimeZoneInfo.Utc);
    }

    /// <summary>A Monday without clock change.</summary>
    public DateTimeOffset Start { get; init; } = new(2026, 6, 15, 0, 0, 0, TimeSpan.Zero);

    public SimulationOptions Options { get; set; }

    public static Tariff CreateTariff(decimal importPrice, decimal exportPrice, params TariffWindow[] windows) => new(
        new TariffDefinition(importPrice, exportPrice, [.. windows], Periods: [], Holidays: []), TimeZoneInfo.Utc);

    /// <summary>Replaces the settings of the site or the battery of the simulated houses.</summary>
    public ConstructedHouse Configure(SiteOptions? site = null, BatteryOptions? battery = null)
    {
        Options = new SimulationOptions(
            site ?? Options.Site, battery ?? Options.Battery, Options.Loads, Options.Circuits, Options.Tariff, Options.TimeZone);
        return this;
    }

    public DateTimeOffset At(double hour) => Start + GetIndex(hour) * Step;

    public ConstructedHouse SetPv(double from, double to, double power) => Set(_pvPower, from, to, power);

    public ConstructedHouse SetBaseLoad(double from, double to, double power) => Set(_baseLoad, from, to, power);

    public ConstructedHouse SetBattery(double from, double to, double power, double level)
    {
        Set(_batteryPower, from, to, power);
        return Set(_batteryLevel, from, to, level);
    }

    /// <summary>Makes the steps uncovered, as if a meter was missing.</summary>
    public ConstructedHouse SetGap(double from, double to) => Set(_baseLoad, from, to, double.NaN);

    public ConstructedHouse SetChargingPower(int number, double from, double to, double power) => Set(_chargingPower[number - 1], from, to, power);

    /// <summary>Records whether the manager controlled the loads. Elsewhere it is not known.</summary>
    public ConstructedHouse SetControlling(double from, double to, bool isControlling = true) => Set(_isControlling, from, to, isControlling ? 1 : 0);

    /// <summary>Records the mode of a load. Elsewhere it is not known.</summary>
    public ConstructedHouse SetMode(int number, double from, double to, FlexibleLoadMode mode) => Set(_control[number - 1].Modes, from, to, (double)mode);

    /// <summary>Records whether another manager controlled a load.</summary>
    public ConstructedHouse SetSteeredByOther(int number, double from, double to, bool isSteered = true) =>
        Set(_control[number - 1].IsSteeredByOther, from, to, isSteered ? 1 : 0);

    /// <summary>Records what the manager, or the other one, asked of a load and why.</summary>
    public ConstructedHouse SetRequest(int number, double from, double to, double power, LoadReasonKind reason)
    {
        Set(_control[number - 1].RequestedPowers, from, to, power);
        return Set(_control[number - 1].Reasons, from, to, (double)reason);
    }

    /// <summary>Adds a session without recorded power.</summary>
    public ConstructedHouse AddSession(int number, double pluggedIn, double? unplugged, decimal energy, decimal maximumPower = 11040m, decimal coveredShare = 1m)
    {
        _sessions.Add(new ChargingSession(
            CreateCharger(number).Id, At(pluggedIn), unplugged is { } hour ? At(hour) : null, energy, maximumPower, null, null, coveredShare));
        return this;
    }

    /// <summary>Adds a car that charges from its plug in with full power until it has its energy, which takes whole steps.</summary>
    public ConstructedHouse AddCar(int number, double pluggedIn, double? unplugged, decimal energy, decimal power = 11040m)
    {
        SetChargingPower(number, pluggedIn, pluggedIn + (double)(energy / power), (double)power);
        return AddSession(number, pluggedIn, unplugged, energy, power);
    }

    /// <summary>Adds a car of 60 kWh with an efficiency of 0.9 to a charger.</summary>
    public ConstructedHouse AddVehicle(
        int number, string name, decimal minimumLevel = 0.3m, WhenUnknown whenUnknown = WhenUnknown.SurplusOnly) => ChangeLoad(number, load =>
    {
        var recorded = new RecordedVehicle(load.Charger.Id, name, $"/{name}/Level", $"/{name}/Limit", $"/{name}/IsPluggedIn", $"/{name}/IsCharging");
        return load with
        {
            Vehicles = new SimulatedVehicles([.. load.Vehicles?.Vehicles ?? [], new SimulatedVehicle(recorded, 60_000m, 0.9m, minimumLevel)], whenUnknown)
        };
    });

    /// <summary>Changes the last added session.</summary>
    public ConstructedHouse ChangeSession(Func<ChargingSession, ChargingSession> change)
    {
        _sessions[^1] = change(_sessions[^1]);
        return this;
    }

    /// <summary>
    /// Lets the car of the last added session measure its level before the plug in or while it is plugged in. Nothing is recorded about what it charged.
    /// </summary>
    public ConstructedHouse ReportLevel(string name, double hour, decimal level, decimal? chargeLimit = null) => ChangeSession(session =>
    {
        var reading = new VehicleReading(level, At(hour));
        var readings = session.Readings ?? new SessionReadings(
            name, null, [], chargeLimit is { } limit ? [new VehicleReading(limit, At(hour))] : [], 0m, EnergySinceLastReading: session.Energy, Energy: 0m);
        return session with
        {
            Readings = reading.MeasuredAt < session.PluggedInAt
                ? readings with { AtPlugIn = reading }
                : readings with { SincePlugIn = [.. readings.SincePlugIn, reading] }
        };
    });

    /// <summary>The recorded values, with a grid meter that shows the rest, plus an error in W.</summary>
    public HouseTimeline CreateTimeline(double gridError = 0d)
    {
        var gridPower = _baseLoad
            .Select((power, index) => power + _chargingPower.Sum(charger => charger[index]) - _pvPower[index] - _batteryPower[index] + gridError)
            .ToArray();

        return new HouseTimeline(
            Start,
            Step,
            [.. Options.Loads.Select(load => load.Charger.Id)],
            new TimelineValues(gridPower, _pvPower, _batteryPower, _batteryLevel, _baseLoad, [.. _chargingPower]),
            [.. _sessions.Select(AddChargingTimes).OrderBy(session => session.PluggedInAt)])
        {
            Control = new ControlValues(_isControlling, [.. _control])
        };
    }

    public SimulationUpdate Run(double gridError = 0d)
    {
        var engine = new SimulationEngine(Options);
        return engine.Run(engine.Start(Start), CreateTimeline(gridError));
    }

    /// <summary>Replaces the recorded battery by what an ideal battery would do.</summary>
    public ConstructedHouse RecordBattery(BatteryOptions battery, decimal initialLevel)
    {
        Configure(battery: battery);
        var house = new VirtualHouse(battery, initialLevel);
        for (var index = 0; index < _batteryPower.Length; index++)
        {
            var loadPower = _baseLoad[index] + _chargingPower.Sum(charger => charger[index]);
            var level = house.BatteryLevel;
            house = house.Step((decimal)_pvPower[index], (decimal)loadPower, Step, out var step);
            _batteryPower[index] = (double)step.BatteryPower;
            _batteryLevel[index] = (double)level;
        }

        return this;
    }

    public ConstructedHouse ChangeLoad(int number, Func<SimulatedLoad, SimulatedLoad> change)
    {
        Options = Options with { Loads = Options.Loads.SetItem(number - 1, change(Options.Loads[number - 1])) };
        return this;
    }

    /// <summary>Puts all chargers in one circuit.</summary>
    public ConstructedHouse ShareCircuit(decimal maximumCurrent, bool isEnforcedByDevices)
    {
        var circuit = new CircuitInput("Chargers", Parent: null, MaximumPower: null, maximumCurrent, isEnforcedByDevices, UnmanagedPower: 0m);
        Options = Options with
        {
            Circuits = [circuit],
            Loads = [.. Options.Loads.Select(load => load with { Circuit = circuit.Name })]
        };
        return this;
    }

    private ChargingSession AddChargingTimes(ChargingSession session)
    {
        var powers = _chargingPower[Options.Loads.Select(load => load.Charger.Id).ToList().IndexOf(session.LoadId)];
        var first = (int)((session.PluggedInAt - Start) / Step);
        var end = session.UnpluggedAt is { } unpluggedAt ? (int)((unpluggedAt - Start) / Step) : powers.Length;
        var steps = Enumerable.Range(first, end - first).Where(index => powers[index] >= 500d).ToArray();
        var isCharging = session.UnpluggedAt is null && steps.Length > 0 && steps[^1] == end - 1;
        return session with
        {
            ChargingStartedAt = steps.Length > 0 ? Start + steps[0] * Step : null,
            ChargingEndedAt = steps.Length > 0 && !isCharging ? Start + (steps[^1] + 1) * Step : null
        };
    }

    private static RecordedCharger CreateCharger(int number) =>
        new($"Car {number}", $"/Car{number}/Power", $"/Car{number}/IsPluggedIn", ReportingDelay: TimeSpan.Zero);

    private static LoadControlValues CreateControl(int count) => new(CreateUnknown(count), CreateUnknown(count), CreateUnknown(count), CreateUnknown(count), new bool[count]);

    private static double[] CreateUnknown(int count) => [.. Enumerable.Repeat(double.NaN, count)];

    private static int GetIndex(double hours) => (int)Math.Round(hours * 120);

    private ConstructedHouse Set(double[] values, double from, double to, double value)
    {
        Array.Fill(values, value, GetIndex(from), GetIndex(to) - GetIndex(from));
        return this;
    }
}
