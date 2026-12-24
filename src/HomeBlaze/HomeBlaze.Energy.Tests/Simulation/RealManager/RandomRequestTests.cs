using System.Globalization;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Tariffs;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.RealManager;

/// <summary>
/// Compares the results of random houses with a second calculation that knows what the car can draw. The car is often slower than its charger, and an active
/// manager steers it, leaves it alone or keeps it off. In some houses the load was renamed, so that nothing is known about it before. More houses with the
/// environment variable <c>ENERGY_SWITCH_HOUSES</c>.
/// </summary>
public class RandomRequestTests
{
    private const int StepCount = 3 * 2880;
    private const double ChargerPower = 11_040d;

    private static readonly DateTimeOffset Start = RandomDays.Start;

    private static readonly RecordedSources Sources = new(
        [new("/Grid", false)], [new("/Sun", false)], false, [new("Battery", "/Battery/Power", false, "/Battery/Level", 10m)],
        [new("Car", "/Car/Power", "/Car/IsPluggedIn", TimeSpan.Zero) { Control = new("/Mode", "/Request", "/Reason", "/Control") }])
    {
        IsControllingPath = "/IsControlling",
        OtherManagers = [new("Car", "/Other/IsControlling", "/Other/Request", "/Other/Reason", "/Other/Control")]
    };

    private static readonly int HouseCount =
        int.TryParse(Environment.GetEnvironmentVariable("ENERGY_SWITCH_HOUSES"), CultureInfo.InvariantCulture, out var count) ? count : 6;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAManagerSteersACarOnlySometimes_ThenASecondCalculationGivesTheSame(bool isOther)
    {
        var (knownCount, unknownCount) = (0, 0);
        for (var seed = 1; seed <= HouseCount; seed++)
        {
            // Arrange
            var day = new RandomDay(new Random(seed), isOther);
            var engine = new SimulationEngine(CreateOptions());

            // Act
            var timeline = await day.House.ReadAsync(Sources, Start, Start.AddSeconds(30 * StepCount));
            var results = engine.Run(engine.Start(Start), timeline).Results;

            // Assert
            Assert.Equal(1m, results.CoveredShare);
            var (without, with) = (day.Recalculate(isFollowing: false), day.Recalculate(isFollowing: !isOther));
            AssertSame(seed, without, results.WithoutManager);
            AssertSame(seed, with, results.WithManager);
            knownCount += day.Sessions.Count(session => session.IsKnown);
            unknownCount += day.Sessions.Count(session => !session.IsKnown);
        }

        Assert.True(knownCount > HouseCount && unknownCount > HouseCount / 4, $"{knownCount} known and {unknownCount} unknown cars are too few.");
    }

    private static SimulationOptions CreateOptions()
    {
        var house = new ConstructedHouse(1).Configure(battery: new BatteryOptions(8000m, 0.1m, 4000m, 4000m, 0.81m));
        return house.Options with
        {
            Loads = [SimulatedLoad.Create(Sources.Chargers.Single(), phases: 3, maximumCurrent: 16m, voltage: 230m).WithMode(FlexibleLoadMode.Normal)],
            Tariff = ConstructedHouse.CreateTariff(0.3m, 0.08m, new TariffWindow((TariffDays)7, new TimeOnly(22, 0), new TimeOnly(6, 0), 0.2m, 0.05m))
        };
    }

    private static void AssertSame(int seed, RecalculatedHouse expected, EnergyTotals actual)
    {
        var differences = new[]
        {
            expected.Cost * 1000d - (double)actual.Cost * 1000d,
            expected.BatteryChange - (double)actual.BatteryChange,
            expected.MissingEnergy - (double)actual.MissingEnergy,
            expected.ChargedEnergy - (double)actual.Loads.Sum(load => load.Energy.Total)
        };
        Assert.True(Array.TrueForAll(differences, difference => Math.Abs(difference) < 0.001d), $"Seed {seed}: differs by {string.Join(", ", differences)}.");
    }

    private sealed record Session(int From, int To, bool IsKnown, double Power, double Energy);

    /// <summary>Three days of a house with one car that takes all it gets. It always charges at once when nobody holds it back.</summary>
    private sealed class RandomDay
    {
        private readonly double[] _sun = new double[StepCount];
        private readonly double[] _consumption = new double[StepCount];
        private readonly double[] _power = new double[StepCount];
        private readonly double[] _limit = new double[StepCount];
        private readonly bool[] _isActive = new bool[StepCount];
        private readonly bool[] _isHeldBack = new bool[StepCount];
        private readonly double _carPower;
        private readonly double _batteryLevel;

        // Otherwise it is soon known what the car can draw, and nothing depends on the times in which the manager left it alone.
        private readonly bool _isAlwaysActive;
        private readonly int _highestRequest;

        public RandomDay(Random random, bool isOther)
        {
            _carPower = random.Next(2) == 0 ? random.Next(3000, 11_040) : ChargerPower;
            _batteryLevel = random.Next(10, 101) / 100d;
            (_isAlwaysActive, _highestRequest) = (random.Next(2) == 0, random.Next(4141, 11_042));
            House.Record("/Battery/Power", Start, 0m).Record("/Battery/Level", Start, (decimal)_batteryLevel)
                .Record("/Car/Power", Start, 0m).RecordPluggedIn("/Car/IsPluggedIn", Start, false)
                .RecordPluggedIn(isOther ? "/IsControlling" : "/Other/IsControlling", Start, false);
            Fill(random, 90, (from, to) => Array.Fill(_sun, random.Next(0, 12_000), from, to - from));
            Fill(random, 60, (from, to) => Array.Fill(_consumption, random.Next(0, 3_000), from, to - from));

            // Without a rename, everything is known.
            var renamedAt = random.Next(2) == 0 ? 0 : random.Next(StepCount);
            Fill(random, 200, (from, to) => Control(random, isOther ? "/Other" : string.Empty, from, to, isKnown: from >= renamedAt));
            AddSessions(random);
            for (var index = 0; index < StepCount; index++)
            {
                House.Record("/Sun", At(index), (decimal)_sun[index]).Record("/Car/Power", At(index), (decimal)_power[index])
                    .Record("/Grid", At(index), (decimal)(_consumption[index] + _power[index] - _sun[index]));
            }
        }

        public RecordedHouse House { get; } = new(Start.AddHours(-1), Start.AddDays(3).AddHours(1));

        public List<Session> Sessions { get; } = [];

        public RecalculatedHouse Recalculate(bool isFollowing)
        {
            var house = new RecalculatedHouse(_batteryLevel, 1);
            for (var index = 0; index < StepCount; index++)
            {
                var session = Sessions.Find(entry => entry.From <= index && index < entry.To);
                house.Step(
                    _sun[index],
                    _consumption[index],
                    index % 2880 / 120 is >= 22 or < 6 ? (0.2d, 0.05d) : (0.3d, 0.08d),
                    [session is null ? null : (session.Energy, session.Power)],
                    [_power[index]],
                    isFollowing && _isActive[index]);
                if (session?.To == index + 1)
                {
                    house.Leave(0, session.Energy);
                }
            }

            return house;
        }

        private static DateTimeOffset At(int index) => Start.AddSeconds(30 * index);

        private static void Fill(Random random, int averageLength, Action<int, int> set)
        {
            for (var index = 0; index < StepCount;)
            {
                var end = Math.Min(StepCount, index + random.Next(1, 2 * averageLength));
                set(index, end);
                index = end;
            }
        }

        private void Control(Random random, string manager, int from, int to, bool isKnown)
        {
            // Nothing is asked of a load that runs by itself, also while the manager is active. Somebody else can have paused it. A charger that is given back
            // or has refused its commands still holds the last limit.
            var requestedPower = random.Next(3) == 0 ? 0 : random.Next(4140, _highestRequest);
            var (isActive, state, request, limit) = random.Next(_isAlwaysActive ? 2 : 0, 8) switch
            {
                0 or 1 => (false, LoadControlState.NotControlled, (decimal?)null, ChargerPower),
                2 => (true, LoadControlState.NotControlled, null, ChargerPower),
                3 => (true, random.Next(2) == 0 ? LoadControlState.GivingBack : LoadControlState.Refused, null, from > 0 ? _limit[from - 1] : ChargerPower),
                4 => (true, LoadControlState.LeftToOwner, null, 0d),
                5 => (true, LoadControlState.KeptOff, 0m, 0d),
                _ => (true, LoadControlState.Steering, requestedPower, requestedPower)
            };
            House.RecordPluggedIn($"{manager}/IsControlling", At(from), isActive);
            if (isKnown)
            {
                House.RecordName<LoadControlState>($"{manager}/Control", At(from), state).Record($"{manager}/Request", At(from), request);
            }

            // A car that takes clearly less than it is asked for shows what it can.
            var isFree = isKnown && state is not (LoadControlState.GivingBack or LoadControlState.Refused) && (request is null || _carPower < (double)request * 0.9d);
            Array.Fill(_isActive, isActive, from, to - from);
            Array.Fill(_limit, limit, from, to - from);
            Array.Fill(_isHeldBack, isActive && !isFree, from, to - from);
        }

        private void AddSessions(Random random)
        {
            for (var from = random.Next(5, 500); from < StepCount - 200;)
            {
                var to = Math.Min(StepCount - 20, from + random.Next(60, 1500));
                for (var index = from; index < to; index++)
                {
                    _power[index] = Math.Min(_carPower, _limit[index]);
                }

                House.RecordPluggedIn("/Car/IsPluggedIn", At(from), true).RecordPluggedIn("/Car/IsPluggedIn", At(to), false);

                // As soon as the car was once free, it is known what it can draw.
                var isKnown = Enumerable.Range(from, to - from).Any(index => _power[index] > 0d && !_isHeldBack[index]);
                var power = isKnown || Sessions.Exists(session => session.IsKnown) ? _carPower : ChargerPower;
                Sessions.Add(new Session(from, to, isKnown, power, _power[from..to].Sum() / 120d));
                from = to + random.Next(20, 800);
            }
        }
    }
}
