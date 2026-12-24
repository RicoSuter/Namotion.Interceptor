using System.Globalization;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.Energy.Tariffs;
using HomeBlaze.Energy.Tests.Testing;
using static HomeBlaze.Energy.Tests.Testing.ResultDescription;

namespace HomeBlaze.Energy.Tests.Simulation.RealManager;

/// <summary>
/// Compares the results of random houses with a second calculation, while the energy manager is switched on and off at random times. More houses with the
/// environment variable <c>ENERGY_SWITCH_HOUSES</c>.
/// </summary>
public class RandomSwitchTests
{
    private const int StepCount = 3 * 2880;
    private const int ChargerCount = 2;

    private static readonly int HouseCount =
        int.TryParse(Environment.GetEnvironmentVariable("ENERGY_SWITCH_HOUSES"), CultureInfo.InvariantCulture, out var count) ? count : 6;

    [Fact]
    public void WhenTheManagerIsSwitchedAtRandomTimes_ThenASecondCalculationGivesTheSame()
    {
        for (var seed = 1; seed <= HouseCount; seed++)
        {
            // Arrange
            var day = new RandomDay(new Random(seed));

            // Act
            var results = day.House.Run().Results;

            // Assert
            var (without, with) = (day.Recalculate(hasManager: false), day.Recalculate(hasManager: true));
            AssertSame(seed, without, results.WithoutManager);
            AssertSame(seed, with, results.WithManager);
            var saving = without.Cost - with.Cost
                + (with.BatteryChange - without.BatteryChange - with.MissingEnergy + without.MissingEnergy) / 1000d * day.AverageImportPrice;
            Assert.True(Math.Abs(saving - (double)results.Saving) < 1e-6, $"Seed {seed}: the saving is {results.Saving} instead of {saving}.");
            AssertPartsAddUp(results);
            Assert.Equal(day.ActiveShare, (double)results.Days.Sum(entry => entry.ActiveShare * entry.CoveredShare) / results.Days.Length / (double)results.CoveredShare, 9);
        }
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Normal)]
    [InlineData(FlexibleLoadMode.Optimize)]
    public void WhenACopySimulatesNextToTheActiveManager_ThenOnlyItsOwnHouseIsDifferent(FlexibleLoadMode mode)
    {
        for (var seed = 1; seed <= HouseCount / 2; seed++)
        {
            // Arrange: the same days with the active manager, with a copy that only simulates, and with a manager that knows nothing about the other one.
            var active = new RandomDay(new Random(seed)).House.Run().Results;
            var day = new RandomDay(new Random(seed), Manager.Other, mode);

            // Act
            var copy = day.House.Run().Results;
            var alone = new RandomDay(new Random(seed), Manager.None, mode).House.Run().Results;

            // Assert
            Assert.Equal(Describe(active.WithoutManager), Describe(copy.WithoutManager));
            Assert.Equal(Describe(ModelDeviation.Create(active)), Describe(ModelDeviation.Create(copy)));
            Assert.Equal(active.Days.Select(entry => Describe((entry.Reference, entry.ActiveShare))), copy.Days.Select(entry => Describe((entry.Reference, entry.OtherActiveShare))));
            Assert.All(copy.Days, entry => Assert.Equal(0m, entry.ActiveShare));

            // All cars can draw what they are known to draw, so its own house is the one of a manager that was never active.
            Assert.Equal(Describe(alone.WithManager), Describe(copy.WithManager));
            if (mode == FlexibleLoadMode.Normal)
            {
                AssertSame(seed, day.Recalculate(hasManager: false), copy.WithManager);
                Assert.Equal(0m, copy.Saving);
            }
        }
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

    private static void AssertPartsAddUp(SimulationComparison results)
    {
        Assert.Equal(results.WithManager.Loads.Sum(load => load.Energy.Total), results.Sessions.Sum(session => session.WithManager.Energy.Total), 6);
        Assert.Equal(results.WithManager.MissingEnergy, results.Sessions.Sum(session => session.WithManager.MissingEnergy), 6);
        Assert.All(results.Sessions, session =>
        {
            // Both cars want the same, so the saving never comes from a car that got less, and none gets more than the real one.
            Assert.Equal(session.Real.Energy.Total, session.WithManager.Energy.Total + session.WithManager.MissingEnergy, 3);
            Assert.Equal(session.Real.Energy.Total, session.WithoutManager.Energy.Total + session.WithoutManager.MissingEnergy, 3);

            // A car that arrived while the manager was active and left while it still was did the same as the real one.
            if (session.ActiveShare == 1m)
            {
                Assert.Equal((double)session.Real.Energy.Total, (double)session.WithManager.Energy.Total, 3);
                Assert.Equal((session.Real.StartedAt, session.Real.EndedAt), (session.WithManager.StartedAt, session.WithManager.EndedAt));
            }
        });
    }

    private enum Manager
    {
        Own,
        Other,
        None
    }

    /// <summary>Three days of a house with two cars that charge as they like. The mode is Normal, so that the simulated manager lets them charge at once.</summary>
    private sealed class RandomDay
    {
        private readonly double[] _sun = new double[StepCount];
        private readonly double[] _consumption = new double[StepCount];
        private readonly bool[] _isActive = new bool[StepCount];
        private readonly bool[] _isMissing = new bool[StepCount];
        private readonly double[][] _recordedPowers = [.. Enumerable.Range(0, ChargerCount).Select(_ => new double[StepCount])];
        private readonly (double Energy, double Power)?[][] _cars = [.. Enumerable.Range(0, ChargerCount).Select(_ => new (double, double)?[StepCount])];
        private readonly double _batteryLevel;
        private readonly Manager _manager;

        public RandomDay(Random random, Manager manager = Manager.Own, FlexibleLoadMode mode = FlexibleLoadMode.Normal)
        {
            _manager = manager;
            House = new ConstructedHouse(StepCount / 120d, ChargerCount);
            House.Options = House.Options with
            {
                Tariff = ConstructedHouse.CreateTariff(0.3m, 0.08m, new TariffWindow((TariffDays)7, new TimeOnly(22, 0), new TimeOnly(6, 0), 0.2m, 0.05m))
            };
            _batteryLevel = random.Next(10, 101) / 100d;
            Fill(random, 90, (from, to) => Set(_sun, from, to, random.Next(0, 12_000), House.SetPv));
            Fill(random, 60, (from, to) => Set(_consumption, from, to, random.Next(0, 3_000), House.SetBaseLoad));
            House.SetBattery(0, StepCount / 120d, 0, _batteryLevel).Configure(battery: new BatteryOptions(8000m, 0.1m, 4000m, 4000m, 0.81m));
            Fill(random, random.Next(60, 3000), (from, to) => SetActive(from, to, random.Next(2) == 0));
            for (var charger = 1; charger <= ChargerCount; charger++)
            {
                House.SetMode(charger, 0, StepCount / 120d, mode);
                Fill(random, 800, (from, to) => AddCar(random, charger, from + random.Next(2, 20), to));
            }

            for (var gap = random.Next(4); gap > 0; gap--)
            {
                var from = random.Next(1, StepCount - 100);
                SetGap(from, from + random.Next(1, 100));
            }

            AddSessions();
        }

        public ConstructedHouse House { get; }

        public double ActiveShare => CoveredSteps.Average(index => _isActive[index] ? 1d : 0d);

        public double AverageImportPrice => CoveredSteps.Average(index => GetPrices(index).Import);

        private IEnumerable<int> CoveredSteps => Enumerable.Range(0, StepCount).Where(index => !_isMissing[index]);

        public RecalculatedHouse Recalculate(bool hasManager)
        {
            var house = new RecalculatedHouse(_batteryLevel, ChargerCount);
            for (var index = 0; index < StepCount; index++)
            {
                if (!_isMissing[index])
                {
                    var step = index;
                    house.Step(
                        _sun[index],
                        _consumption[index],
                        GetPrices(index),
                        Array.ConvertAll(_cars, cars => cars[step]),
                        Array.ConvertAll(_recordedPowers, powers => powers[step]),
                        hasManager && _isActive[index]);
                }

                for (var charger = 0; charger < ChargerCount; charger++)
                {
                    if (_cars[charger][index] is { } car && (index + 1 == StepCount || _cars[charger][index + 1] is null))
                    {
                        house.Leave(charger, car.Energy);
                    }
                }
            }

            return house;
        }

        private static (double Import, double Export) GetPrices(int index) => index % 2880 / 120 is >= 22 or < 6 ? (0.2d, 0.05d) : (0.3d, 0.08d);

        private static void Fill(Random random, int averageLength, Action<int, int> set)
        {
            for (var index = 0; index < StepCount;)
            {
                var end = Math.Min(StepCount, index + random.Next(1, 2 * averageLength));
                set(index, end);
                index = end;
            }
        }

        private static void Set(double[] values, int from, int to, double value, Func<double, double, double, ConstructedHouse> record)
        {
            Array.Fill(values, value, from, to - from);
            record(from / 120d, to / 120d, value);
        }

        private void SetActive(int from, int to, bool isActive)
        {
            Array.Fill(_isActive, isActive, from, to - from);
            if (_manager != Manager.None)
            {
                House.SetControlling(from / 120d, to / 120d, isActive && _manager == Manager.Own);
                House.SetSteeredByOther(1, from / 120d, to / 120d, isActive && _manager == Manager.Other);
                House.SetSteeredByOther(2, from / 120d, to / 120d, isActive && _manager == Manager.Other);
            }
        }

        private void SetGap(int from, int to)
        {
            Array.Fill(_isMissing, true, from, to - from);
            House.SetGap(from / 120d, to / 120d);
        }

        // It draws nothing now and then, as if it waited for the sun.
        private void AddCar(Random random, int charger, int from, int to)
        {
            if (to - from < 5)
            {
                return;
            }

            for (var index = from; index < to;)
            {
                var end = Math.Min(to, index + random.Next(1, 200));
                var power = random.Next(2) == 0 ? 0 : random.Next(1400, 11_040);
                Set(_recordedPowers[charger - 1], index, end, power, (start, stop, value) => House.SetChargingPower(charger, start, stop, value));
                index = end;
            }

            Array.Fill(_cars[charger - 1], (0d, random.Next(5000, 11_040)), from, to - from);
        }

        // After the gaps, because what is missing in the recording is missing in the energy as well.
        private void AddSessions()
        {
            for (var charger = 0; charger < ChargerCount; charger++)
            {
                var from = 0;
                while (from < StepCount)
                {
                    var isEmpty = _cars[charger][from] is null;
                    var to = Array.FindIndex(_cars[charger], from, car => car is null != isEmpty) is var end and > 0 ? end : StepCount;
                    if (_cars[charger][from] is { Power: var power })
                    {
                        var energy = Enumerable.Range(from, to - from).Where(index => !_isMissing[index]).Sum(index => _recordedPowers[charger][index] / 120d);
                        Array.Fill(_cars[charger], (energy, power), from, to - from);
                        House.AddSession(charger + 1, from / 120d, to / 120d, (decimal)energy, (decimal)power);
                    }

                    from = to;
                }
            }
        }
    }
}
