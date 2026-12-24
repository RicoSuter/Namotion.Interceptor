using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Loads.Chargers;

/// <summary>The serial number changes in the middle of a call, so that another charger answers from then on.</summary>
public class ChargerIdentityTests
{
    [Fact]
    public async Task WhenAnotherChargerAnswersAfterTheFirstCommandOfAHandBack_ThenItDoesNotGetTheSecondOne()
    {
        // Arrange
        await using var car = await CreatePausedAsync();
        car.Charger.Sent = _ => Replace(car);

        // Act
        var exception = await car.FailAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Contains("another wallbox", exception.Message);
        Assert.Equal("Resume", car.TakeCommands());
        Assert.NotEqual(LoadChanges.None, car.Saved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAnotherChargerAnswersWhileTheChangesAreSaved_ThenItGetsNoCommand(bool isSteeredOn)
    {
        // Arrange
        await using var car = await CreatePausedAsync();
        car.Saving = isSaved =>
        {
            if (isSaved)
            {
                Replace(car);
            }
        };

        // Act
        var exception = await car.FailAsync(isSteeredOn ? LoadSetpoint.OfPower(6 * SteeredCharger.Step) : LoadSetpoint.Normal);

        // Assert
        Assert.Contains("another wallbox", exception.Message);
        Assert.Empty(car.TakeCommands());
    }

    private static async Task<SteeredCharger> CreatePausedAsync()
    {
        var car = new SteeredCharger();
        car.Charger.SerialNumber = "A";
        await car.TakeOverAsync();
        await car.ChargeAsync(6);
        await car.ChargeAsync(6);
        await car.ChargeAsync(6);
        await car.ApplyAsync(LoadSetpoint.Off);
        Assert.Equal("6 A, Pause", car.TakeCommands());
        return car;
    }

    // Its owner has set 10 A.
    private static void Replace(SteeredCharger car)
    {
        car.Charger.SerialNumber = "B";
        car.Charger.Situation = new ChargerSituation { Current = 10 };
        car.Charger.Poll();
    }
}
