using HomeBlaze.Energy.Tests.Testing.Live;

namespace HomeBlaze.Energy.Tests.Site.Reading;

/// <summary>
/// The whole loop with a grid meter that stands still while its device reports, and with healthy ones that only look like it.
/// </summary>
public class FrozenMeterLoopTests
{
    private const double FreezesAt = 45;
    private const string Problem = "seems to stand still";

    private static readonly Func<TimeSpan, decimal> Clouds = LiveSun.CreateRandomClouds(seed: 20260615);

    // The last one is the worst case: a minute after the meter, the sun is gone as well.
    private static readonly Func<TimeSpan, decimal>[] Suns = [_ => 9000m, Clouds, time => time.TotalMinutes < FreezesAt + 1 ? 9000m : 0m];

    public enum Battery
    {
        None,
        Working,
        Full,
        Empty,
        Idle
    }

    public static TheoryData<int, Battery> FrozenMeters
    {
        get
        {
            var data = new TheoryData<int, Battery>();
            foreach (var (power, battery) in
                from power in new[] { -2500, -800, 20, 1500 }
                from battery in Enum.GetValues<Battery>()
                where (power, battery) != (20, Battery.Working)
                select (power, battery))
            {
                data.Add(power, battery);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(FrozenMeters))]
    public async Task WhenTheMeterFreezes_ThenNoCarChargesForLongWithoutAnAlarm(int frozenPower, Battery battery)
    {
        var alarms = 0;
        foreach (var options in CreateHouses(battery, Suns, pollingOffsets: [0, 35, 65]))
        {
            // Arrange
            await using var house = (options with { GridFreezesAt = FreezesAt, FrozenGridPower = frozenPower }).Create();

            // Act
            house.RunUntil(FreezesAt + 17);

            // Assert: without an alarm, no car charges anymore, or a battery still charges near 0. In the worst case a car charged with 11 kW for 15 min.
            var isAlarmed = house.Problems.Count > 0;
            var isBalanced = Math.Abs(frozenPower) < 300 && house.Cycles[^1].BatteryPower != 0m;
            var importedEnergy = house.After(FreezesAt).Sum(cycle => Math.Max(0m, cycle.GridPower)) / 120m;
            var description = $"{options}, {importedEnergy:0} Wh\n{house.Describe()}";
            Assert.True(isAlarmed || isBalanced || house.Cycles[^1].Setpoints.All(setpoint => setpoint == 0m), description);
            Assert.True(house.Problems.All(problem => problem.Time.TotalMinutes > FreezesAt && problem.Problem.Contains(Problem)), description);
            Assert.True(importedEnergy < 2800m, description);
            alarms += isAlarmed ? 1 : 0;
        }

        Assert.True(alarms > 0, "No house has noticed it.");
    }

    [Fact]
    public async Task WhenTheMeterFreezesNearZeroNextToAWorkingBattery_ThenTheBatteryShowsWhatIsMissing()
    {
        foreach (var options in CreateHouses(Battery.Working, Suns, pollingOffsets: [0, 35, 65]))
        {
            // Arrange: this is never noticed, because the meter of a healthy house can look the same.
            await using var house = (options with { GridFreezesAt = FreezesAt, FrozenGridPower = 20 }).Create();

            // Act
            house.RunUntil(FreezesAt + 240);

            // Assert
            var importedEnergy = house.After(FreezesAt).Sum(cycle => Math.Max(0m, cycle.GridPower)) / 120m;
            Assert.True(house.Problems.Count == 0 && importedEnergy < 500m, $"{options}, {importedEnergy:0} Wh\n{house.Describe()}");
        }
    }

    [Theory]
    [InlineData(-250, 12, 0)]
    [InlineData(-250, 90, 10)]
    [InlineData(20, 90, 10)]
    public async Task WhenTheBatteryRestsAtItsReserve_ThenTheMeterIsNoticedSoonAfterTheSunHasGone(int frozenPower, int restPower, int restNoise)
    {
        foreach (var options in CreateHouses(Battery.Working, [Suns[^1]], pollingOffsets: [0, 35, 65]))
        {
            // Arrange: as long as the battery charges, the meter could be healthy.
            await using var house = (options with
            {
                GridFreezesAt = FreezesAt, FrozenGridPower = frozenPower, BatteryReserve = 0.6, BatteryRestPower = restPower, BatteryRestNoise = restNoise
            }).Create();

            // Act
            house.RunUntil(FreezesAt + 240);

            // Assert
            var importedEnergy = house.After(FreezesAt).Sum(cycle => Math.Max(0m, cycle.GridPower)) / 120m;
            var description = $"{options}, {importedEnergy:0} Wh\n{house.Describe()}";
            Assert.True(house.Problems.Count > 0 && house.Problems[0].Time.TotalMinutes <= FreezesAt + 17, description);
            Assert.True(importedEnergy < 2800m, description);
        }
    }

    [Fact]
    public async Task WhenTheMeterFreezesBeforeTheCarStarts_ThenTheLoopStopsSoonAfterIt()
    {
        // Arrange: the meter says for good that 8.6 kW are exported, so the car would charge with full power, also without sun.
        for (var offset = 0; offset < 90; offset += 5)
        {
            await using var house = new LiveHouseOptions(time => time.TotalMinutes < 20 ? 9000m : 0m) { PollingOffset = offset, GridFreezesAt = 2 }.Create();

            // Act
            house.RunUntil(60);

            // Assert
            var startedAt = house.Cycles.First(cycle => cycle.Setpoints[0] > 0m).Time;
            Assert.True(house.Cycles[^1].Time <= startedAt + TimeSpan.FromMinutes(4), $"{house.Cycles[^1]}\n{house.Describe()}");
            Assert.Contains(Problem, house.Problems[^1].Problem);
        }
    }

    [Theory]
    [InlineData(1, 5)]
    [InlineData(1, 50)]
    [InlineData(10, 5)]
    [InlineData(10, 20)]
    [InlineData(10, 50)]
    public async Task WhenTheMeterIsHealthy_ThenThereIsNoAlarmInEightHours(int meterResolution, int noise)
    {
        foreach (var battery in Enum.GetValues<Battery>())
        {
            foreach (var options in CreateHouses(battery, [LiveSun.GetClearDay, Clouds], pollingOffsets: [35]))
            {
                // Arrange
                await using var house = (options with { MeterResolution = meterResolution, Noise = noise }).Create();

                // Act
                house.RunUntil(8 * 60);

                // Assert
                Assert.True(house.Problems.Count == 0 && house.CommandCount > 0, $"{battery}, {options}\n{house.Describe()}");
            }
        }
    }

    // One car with three phases and two cars with one phase.
    private static IEnumerable<LiveHouseOptions> CreateHouses(Battery battery, Func<TimeSpan, decimal>[] suns, int[] pollingOffsets) =>
        from sun in suns
        from pollingOffset in pollingOffsets
        from carCount in new[] { 1, 2 }
        select new LiveHouseOptions(sun)
        {
            CarCount = carCount,
            Phases = carCount == 1 ? 3 : 1,
            PollingOffset = pollingOffset,
            Noise = 30,
            HasBattery = battery != Battery.None,
            BatteryPower = battery == Battery.Idle ? 0 : 5000,
            BatteryLevel = battery switch { Battery.Full => 1, Battery.Empty => 0.05, _ => 0.6 }
        };
}
