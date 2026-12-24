using System.Globalization;
using HomeBlaze.Energy.Tests.Testing.Control;
using Xunit.Abstractions;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>
/// Days in a house in which everything goes wrong, in random orders with fixed seeds.
/// </summary>
public class RandomHouseTests(ITestOutputHelper output)
{
    // More of them with the environment variables, for example after a change of the control.
    private static readonly int DayCount = GetNumber("ENERGY_CONTROL_DAYS", 1);
    private static readonly int FirstSeed = GetNumber("ENERGY_CONTROL_SEED", 0);

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(true, true, true, true)]
    public async Task WhenAnythingHappens_ThenEveryChargerIsGivenBack(bool isSlow, bool repeats, bool refuses, bool loses)
    {
        var (pause, overload, commands, steeredShare) = (TimeSpan.Zero, TimeSpan.Zero, 0, 0d);
        var (falseAlarm, outageOverload, wait) = (TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero);
        var failures = new List<string>();
        for (var seed = FirstSeed; seed < FirstSeed + DayCount; seed++)
        {
            // Arrange
            await using var run = new RandomHouseRun(seed, new UnreliableCloud(isSlow, repeats, refuses, loses));

            // Act
            await run.RunAsync(days: 1);
            await run.EndControlAsync();

            // Assert: all of them, so that a run with many days shows every failure.
            failures.AddRange(run.FindProblems());
            output.WriteLine(run.Describe());
            (pause, overload) = (Max(run.LongestPause, pause), Max(run.LongestOverloadWithoutLoss, overload));
            falseAlarm = Max(run.LongestFalseAlarm, falseAlarm);
            (outageOverload, wait) = (Max(run.LongestOverloadInOutage, outageOverload), Max(run.LongestWait, wait));
            commands = Math.Max(commands, run.MostCommandsPerHour);
            steeredShare += run.SteeredShare / DayCount;
        }

        Assert.Empty(failures);

        // The reporting delay plus the time until the next poll and step.
        Assert.InRange(overload, TimeSpan.Zero, TimeSpan.FromMinutes(4.5));
        Assert.InRange(pause, TimeSpan.Zero, TimeSpan.FromMinutes(loses ? 30 : 12));
        Assert.InRange(falseAlarm, TimeSpan.Zero, TimeSpan.FromMinutes(1));

        // Never for hours. Some minutes when the pause gets lost, and longer when a car is full or paused by its owner, which nobody can see then.
        Assert.InRange(outageOverload, TimeSpan.Zero, TimeSpan.FromMinutes(20));
        Assert.InRange(wait, TimeSpan.Zero, TimeSpan.FromMinutes(75));
        Assert.InRange(commands, 1, 60);
        Assert.InRange(steeredShare, 0.2, 1);
    }

    private static TimeSpan Max(TimeSpan first, TimeSpan second) => first > second ? first : second;

    private static int GetNumber(string name, int number) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), CultureInfo.InvariantCulture, out var value) ? value : number;
}
