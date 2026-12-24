using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Site;
using HomeBlaze.Energy.Site.Reading;
using HomeBlaze.Energy.Surplus;
using HomeBlaze.Energy.Tests.Testing.Graph;
using Namotion.Interceptor;

namespace HomeBlaze.Energy.Tests.Testing.Live;

/// <summary>
/// A house in a closed loop with the real readers: the meters and the chargers are polled at different times, the surplus follows from what they report
/// last, and the cars follow the setpoints later.
/// </summary>
internal sealed class LiveHouse : IAsyncDisposable
{
    private const decimal HousePower = 400m;
    private const string CircuitName = "Cable";

    private static readonly TimeSpan Step = TimeSpan.FromSeconds(5);
    private static readonly SiteOptions Options = new();

    private readonly PolledDevice _inverter = new();
    private readonly PolledDevice _battery = new();
    private readonly LiveCar[] _cars;
    private readonly Random _noise = new(20261219);
    private readonly LiveSite _site;
    private readonly List<LiveHouseCycle> _cycles = [];
    private readonly List<(TimeSpan Time, string Problem)> _problems = [];
    private ImmutableArray<LoadInput> _loads;
    private TimeSpan _time;

    public LiveHouse(params LiveCar[] cars)
    {
        _cars = cars;
        _loads = [.. cars.Select(car => AllocationScenario.CreateLoad(car.Name) with { PowerModel = car.PowerModel })];
        _site = new LiveSite([("Inverter", _inverter), ("Battery", _battery), .. cars.Select(car => (car.Name, (IInterceptorSubject)car.Charger))]);
        foreach (var car in cars)
        {
            _site.SetLoad(new ChargerLoad { ChargerPath = $"/{car.Name}" }, car.Name);
        }
    }

    /// <summary>The production in W at a time since the start.</summary>
    public required Func<TimeSpan, decimal> Production { get; init; }

    /// <summary>Whether there is a battery at all.</summary>
    public bool HasBattery { get; init; } = true;

    /// <summary>The most in W that the battery balances, 0 for one that is always idle.</summary>
    public decimal MaximumBatteryPower { get; init; }

    /// <summary>The level of the battery, which stays the same. A full one only discharges, an empty one only charges.</summary>
    public decimal BatteryLevel { get; init; } = 0.6m;

    /// <summary>The level down to which the battery discharges.</summary>
    public decimal BatteryReserve { get; init; } = 0.05m;

    /// <summary>The power in W that the battery gives while it rests.</summary>
    public int BatteryRestPower { get; init; }

    /// <summary>The most in W that the power of a resting battery differs from <see cref="BatteryRestPower"/>.</summary>
    public int BatteryRestNoise { get; init; }

    /// <summary>The most in W that the consumption of the house differs from its average. It changes with every step.</summary>
    public int Noise { get; init; } = 5;

    /// <summary>The steps in W that the grid meter reports.</summary>
    public decimal MeterResolution { get; init; } = 1m;

    /// <summary>How long after the one of the grid meter the battery is polled. Both are polled every 15 s.</summary>
    public TimeSpan BatteryPollingOffset { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>When the grid meter stops to change its power, although its device still reports.</summary>
    public TimeSpan GridFreezesAt { get; init; } = TimeSpan.MaxValue;

    /// <summary>The power in W that the grid meter shows when it has stopped, or null for the one that it showed last.</summary>
    public decimal? FrozenGridPower { get; init; }

    /// <summary>The circuit of all cars, whose limit their chargers keep, or null without one.</summary>
    public decimal? CircuitCurrent { get; init; }

    public IReadOnlyList<LiveHouseCycle> Cycles => _cycles;

    /// <summary>The cycles without a decision, and the first input that was missing.</summary>
    public IReadOnlyList<(TimeSpan Time, string Problem)> Problems => _problems;

    /// <summary>The number of commands that were sent to the chargers.</summary>
    public int CommandCount => _cars.Sum(car => car.CommandCount);

    public IEnumerable<LiveHouseCycle> After(double minutes) => _cycles.Where(cycle => cycle.Time >= TimeSpan.FromMinutes(minutes));

    public string Describe() => string.Join('\n', [.. _problems, .. _cycles]);

    public void RunUntil(double minutes)
    {
        _site.Manager.Site = new EnergySite
        {
            GridMeters = [new PowerMeterReference { Path = "/Inverter/Meter/Power" }],
            Batteries = HasBattery
                ? [new BatteryReference { PowerPath = "/Battery/Meter/BatteryPower", LevelPath = "/Battery/Meter/BatteryLevel", Capacity = 10m }]
                : []
        };
        for (; _time < TimeSpan.FromMinutes(minutes); _time += Step, _site.Advance(Step))
        {
            foreach (var car in _cars)
            {
                car.Step(_time);
            }

            var demand = HousePower + _noise.Next(-Noise, Noise + 1) + _cars.Sum(car => car.Draw) - Production(_time);
            var batteryPower = GetBatteryPower(demand);
            Poll(_inverter, TimeSpan.Zero, meter => meter.Power = GetMeterPower(demand - batteryPower) ?? meter.Power);
            Poll(_battery, BatteryPollingOffset, meter => (meter.BatteryPower, meter.BatteryLevel) = (batteryPower, BatteryLevel));
            _site.Write(() => Array.ForEach(_cars, car => car.Poll(_time, _site.Now)));

            if (_time.Ticks % AllocationScenario.ControlInterval.Ticks == 0)
            {
                Decide(demand - batteryPower, batteryPower);
            }
        }
    }

    public ValueTask DisposeAsync() => _site.DisposeAsync();

    private decimal GetBatteryPower(decimal demand)
    {
        var maximumCharge = BatteryLevel < 1m ? MaximumBatteryPower : 0m;
        var maximumDischarge = BatteryLevel > BatteryReserve ? MaximumBatteryPower : 0m;
        var power = HasBattery ? Math.Clamp(demand, -maximumCharge, maximumDischarge) : 0m;
        return HasBattery && power == 0m ? BatteryRestPower + _noise.Next(-BatteryRestNoise, BatteryRestNoise + 1) : power;
    }

    // Null for what it showed before.
    private decimal? GetMeterPower(decimal power) =>
        _time < GridFreezesAt ? Math.Round(power / MeterResolution) * MeterResolution : FrozenGridPower;

    private void Poll(PolledDevice device, TimeSpan offset, Action<TestMeter> change)
    {
        if (_time == TimeSpan.Zero || (_time >= offset && (_time - offset).Ticks % TimeSpan.FromSeconds(15).Ticks == 0))
        {
            _site.Write(() =>
            {
                change(device.Meter);
                device.LastUpdated = _site.Now;
            });
        }
    }

    private void Decide(decimal gridPower, decimal batteryPower)
    {
        var powers = _cars
            .Select((car, index) => _site.ReadLoad(car.LastCommand, _loads[index].State.MeasuredDraw, car.Name))
            .ToArray();
        _loads =
        [
            .. _loads.Select((load, index) => load with
            {
                Power = powers[index].Power,
                IsReady = powers[index].Missing is null,
                SettlingUntil = powers[index].SettlingUntil,
                Circuit = CircuitCurrent is null ? null : CircuitName
            })
        ];
        var site = _site.ReadSite([.. _cars.Zip(powers, (car, power) => (car.Name, power))]);
        if (site.Reading is not { } reading)
        {
            _problems.Add((_time, site.Missing[0].Message));
            return;
        }

        var surplus = SurplusCalculator.Calculate(reading, Options, powers.Where((_, index) => _loads[index].FollowsSurplus).Sum(power => power.CountedPower));
        ImmutableArray<CircuitInput> circuits = CircuitCurrent is { } current ? [new CircuitInput(CircuitName, null, null, current, true, 0m)] : [];
        var decisions = Allocator.Allocate(_site.Now, surplus, _loads, circuits);
        _loads = [.. _loads.Zip(decisions, (load, decision) => load with { State = decision.State })];
        for (var index = 0; index < _cars.Length; index++)
        {
            _cars[index].Send(decisions[index].Setpoint, _time, _site.Now);
        }

        _cycles.Add(new LiveHouseCycle(
            _time, Production(_time), gridPower, batteryPower, surplus.Surplus,
            [.. _cars.Select(car => car.Draw)], [.. powers.Select(power => power.Power)], [.. decisions.Select(decision => decision.Setpoint.Power)]));
    }
}
