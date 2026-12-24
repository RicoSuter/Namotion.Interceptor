using System.Text.Json.Nodes;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Loads.Chargers;

/// <summary>Saved changes that are damaged, come from another version or belong to another charger.</summary>
public class ChargerSavedChangesTests
{
    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("other")]
    [InlineData("""{"version":1,"ownerCurrent":16,"takenOver""")]
    [InlineData("""{"version":1,"ownerCurrent":"high"}""")]
    [InlineData(null)]
    public async Task WhenTheyAreDamaged_ThenNormalReportsItOnceAndResumesTheCarAndLeavesItsCurrentAlone(string? data)
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.Situation = new ChargerSituation { IsPaused = true, Current = 6 };
        car.Saved = new LoadChanges(data!);

        // Act
        var exception = await car.FailAsync(LoadSetpoint.Normal);
        for (var call = 0; call < 3; call++)
        {
            await car.ApplyAsync(LoadSetpoint.Normal);
        }

        // Assert
        Assert.Contains("damaged", exception.Message);
        Assert.Equal("Resume", car.TakeCommands());
        Assert.Equal((false, 6), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
        Assert.Equal(LoadChanges.None, car.Saved);
    }

    [Fact]
    public async Task WhenTheyAreDamagedAndTheLoadIsSteeredOn_ThenItIsReportedOnceAndTheCarCanStillBeGivenBack()
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.Situation = new ChargerSituation { IsPaused = true, Current = 10 };
        car.Saved = new LoadChanges("{");

        // Act
        var exception = await car.FailAsync(LoadSetpoint.Off);
        await car.ApplyAsync(LoadSetpoint.Off);
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Contains("damaged", exception.Message);
        Assert.False(car.Charger.Situation.IsPaused);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAnotherVersionHasWrittenThem_ThenMissingFieldsAreEmptyAndUnknownOnesIgnored(bool hasNulls)
    {
        // Arrange
        await using var car = new SteeredCharger();
        await PauseWithLowerCurrentAsync(car);
        var data = JsonNode.Parse(car.Saved.Data)!.AsObject();
        foreach (var name in new[] { "formerOwnerCurrents", "sentCurrents" })
        {
            Assert.True(data.Remove(name));
            if (hasNulls)
            {
                data[name] = null;
            }
        }

        data["later"] = 1;
        car.Saved = new LoadChanges(data.ToJsonString());

        // Act: the owner also changes the current.
        car.Charger.Situation = car.Charger.Situation with { Current = 11 };
        await car.ApplyAsync(LoadSetpoint.Normal);
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal((false, 11), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
        Assert.True(car.Status.IsLimitChangedByOthers);
    }

    [Theory]
    [InlineData("A", "B", true)]
    [InlineData("A", "A", false)]
    [InlineData("A", null, false)]
    [InlineData(null, "B", false)]
    [InlineData(null, " ", false)]
    public async Task WhenTheChargerAtThePathHasAnotherSerialNumber_ThenNothingIsSentAndTheyStay(string? before, string? after, bool isOther)
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.SerialNumber = before;
        await PauseWithLowerCurrentAsync(car);

        // Act
        car.Charger.SerialNumber = after;
        car.Charger.Situation = car.Charger.Situation with { Current = 8 };
        var saved = car.Saved;
        var exceptions = new List<Exception?>();
        foreach (var setpoint in new[] { LoadSetpoint.Off, LoadSetpoint.OfPower(4140m), LoadSetpoint.Normal })
        {
            exceptions.Add(await Record.ExceptionAsync(() => car.ApplyAsync(setpoint)));
        }

        // Assert
        Assert.All(exceptions, exception => Assert.Equal(isOther, exception is InvalidOperationException { Message: var message } && message.Contains("another wallbox")));
        Assert.Equal((isOther, isOther), (car.TakeCommands().Length == 0, car.Saved == saved));
        Assert.True(car.Status.ObservedChanges is null == isOther);
    }

    [Fact]
    public async Task WhenTheFormerChargerIsBack_ThenWhatItsOwnerHasChangedMeanwhileIsRespected()
    {
        // Arrange
        await using var car = new SteeredCharger();
        car.Charger.SerialNumber = "A";
        await PauseWithLowerCurrentAsync(car);
        car.Charger.Replace("B");
        await car.FailAsync(LoadSetpoint.Normal);

        // Act
        car.Charger.Replace("A");
        car.Charger.Situation = new ChargerSituation { Current = 11 };
        for (var call = 0; call < 3; call++)
        {
            await car.ApplyAsync(LoadSetpoint.Normal);
        }

        // Assert
        Assert.Equal((false, 11), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
        Assert.DoesNotContain("A", car.TakeCommands());
        Assert.Equal(LoadChanges.None, car.Saved);
    }

    [Fact]
    public async Task WhenTheOwnerCorrectsAMistypedSerialNumber_ThenTheCarIsStillGivenBack()
    {
        // Arrange: a charger forgets what it reported with another number, and nothing answers to the mistyped one.
        await using var car = new SteeredCharger();
        car.Charger.SerialNumber = "A";
        await PauseWithLowerCurrentAsync(car);
        (car.Charger.SerialNumber, car.Charger.LastUpdated, car.Charger.IsPluggedIn) = ("B", null, null);
        car.Charger.IsReachable = false;
        for (var cycle = 0; cycle < 4; cycle++)
        {
            await car.AdvanceAsync(TimeSpan.FromSeconds(30));
            await car.FailAsync(cycle % 2 == 0 ? LoadSetpoint.Off : LoadSetpoint.Normal);
            _ = car.Status;
        }

        // Act
        car.Charger.SerialNumber = "A";
        car.Charger.IsReachable = true;
        await car.ApplyAsync(LoadSetpoint.Normal);

        // Assert
        Assert.Equal("Resume, 16 A", car.TakeCommands());
        Assert.Equal((false, 16), (car.Charger.Situation.IsPaused, car.Charger.Situation.Current));
    }

    private static async Task PauseWithLowerCurrentAsync(SteeredCharger car)
    {
        await car.TakeOverAsync();
        await car.ChargeAsync(6);
        await car.ApplyAsync(LoadSetpoint.Off);
        Assert.Equal("6 A, Pause", car.TakeCommands());
    }
}
