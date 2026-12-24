using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Loads.Chargers;

/// <summary>
/// The owner lowers the maximum current at the charger after it was steered for a long time, so that nearly every current was already sent.
/// </summary>
public class ChargerOwnerLimitTests
{
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(240)]
    public async Task WhenTheOwnerLowersTheLimitAfterSteering_ThenItIsKeptReportedAndRestored(int steeredMinutes)
    {
        for (var owner = 6; owner <= 12; owner++)
        {
            for (var seed = 0; seed < 10; seed++)
            {
                // Arrange: the state that the charger shows is always 90 s old.
                await using var car = new SteeredCharger(TimeSpan.FromMinutes(2));
                car.Charger.Lag = TimeSpan.FromSeconds(90);
                var random = new Random(seed);
                await SteerAsync(car, steeredMinutes, () => random.Next(6, 17));
                await SteerAsync(car, minutes: 15, () => 16);

                // Act
                car.Charger.Situation = car.Charger.Situation with { Current = owner };
                var (above, isReported) = (TimeSpan.Zero, false);
                for (var minute = 0; minute < 15; minute++)
                {
                    await SteerAsync(car, minutes: 1, () => 16);
                    above += car.Charger.Situation.Current > owner ? TimeSpan.FromMinutes(1) : TimeSpan.Zero;
                    isReported |= car.Status.IsLimitChangedByOthers;
                }

                await GiveBackAsync(car);

                // Assert
                var sequence = $"{steeredMinutes} min, {owner} A, seed {seed}";
                Assert.True(isReported, $"{sequence}: not reported.");
                Assert.True(above <= TimeSpan.FromMinutes(5), $"{sequence}: {above} above the limit.");
                Assert.True(car.Charger.Situation.Current == owner, $"{sequence}: {car.Charger.Situation.Current} A restored.");
            }
        }
    }

    private static async Task SteerAsync(SteeredCharger car, int minutes, Func<int> getCurrent)
    {
        for (var minute = 0; minute < minutes; minute++)
        {
            await ReadAsync(car);
            await ReadAsync(car);
            await car.ApplyWithoutReadingAsync(LoadSetpoint.OfPower(getCurrent() * SteeredCharger.Step));
        }
    }

    private static async Task GiveBackAsync(SteeredCharger car)
    {
        for (var minute = 0; minute < 30 && car.Saved != LoadChanges.None; minute++)
        {
            await ReadAsync(car);
            await ReadAsync(car);
            await car.ApplyWithoutReadingAsync(LoadSetpoint.Normal);
        }

        Assert.Equal(LoadChanges.None, car.Saved);
    }

    private static async Task ReadAsync(SteeredCharger car)
    {
        await car.AdvanceAsync(Step);
        car.Charger.Poll();
    }
}
