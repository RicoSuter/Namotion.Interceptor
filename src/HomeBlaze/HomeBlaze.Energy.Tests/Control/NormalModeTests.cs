using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>A car in mode Normal on a cable of 16 A that only the manager protects. Without the manager, a pause would last as well.</summary>
public class NormalModeTests
{
    private const string Normal = "Normal";
    private const string Other = "Other";

    [Theory]
    [InlineData(ExternalChange.RespectUntilNotReady)]
    [InlineData(ExternalChange.RespectUntilModeChanged)]
    [InlineData(ExternalChange.Override)]
    public async Task WhenTheOwnerPausesTheCarAndTheCableGetsShort_ThenOnlyItsLimitIsLowered(ExternalChange setting)
    {
        // Arrange
        await using var house = CreateHouse();
        house.GetLoad(Normal).ExternalChange = setting;
        SetPluggedIn(house, Other, false);
        await house.RunAsync(20);
        house.TakeCommands();

        // Act
        SetPaused(house, Normal, true);
        await house.RunAsync(10);
        SetPluggedIn(house, Other, true);
        await house.RunAsync(60);

        // Assert
        Assert.DoesNotContain(house.Commands, command => command is (_, Normal, "Resume" or "Pause"));
        Assert.True(house.Chargers[Normal].Situation.IsPaused);
        Assert.InRange(house.Chargers[Normal].Situation.Current, 6, 15);

        // Act: he lets it charge again.
        var overload = TimeSpan.Zero;
        house.Stepped = () => overload += house.Chargers.Values.Sum(charger => charger.Situation.Power) > 16 * 690m ? TimeSpan.FromSeconds(30) : TimeSpan.Zero;
        SetPaused(house, Normal, false);
        await house.RunAsync(60);

        // Assert
        Assert.Equal((false, TimeSpan.Zero), (house.Chargers[Normal].Situation.IsPaused, overload));
        Assert.InRange(house.Chargers[Normal].Situation.Current, 8, 15);
    }

    [Fact]
    public async Task WhenTheCarWasPausedBeforeTheManagerTakesItOver_ThenItStaysPausedAndGetsItsLimitBack()
    {
        // Arrange
        await using var house = CreateHouse();
        house.Manager.IsEnabled = false;
        SetPaused(house, Normal, true);
        house.Chargers[Normal].Situation = house.Chargers[Normal].Situation with { Current = 13 };
        await house.RunAsync(5);

        // Act
        house.Manager.IsEnabled = true;
        await house.RunAsync(60);
        Assert.InRange(house.Chargers[Normal].Situation.Current, 6, 12);
        house.Start();
        await house.RunAsync(10);
        house.Manager.IsEnabled = false;
        await house.RunAsync(10);

        // Assert
        Assert.DoesNotContain(house.Commands, command => command is (_, Normal, "Resume" or "Pause"));
        Assert.Equal((true, 13), (house.Chargers[Normal].Situation.IsPaused, house.Chargers[Normal].Situation.Current));
        Assert.Empty(house.Data.GetDeviceFiles());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenTheManagerHadPausedTheCar_ThenItIsResumedAfterTheSwitchToNormal(bool isHostDown)
    {
        // Arrange
        await using var house = CreateHouse();
        house.GetLoad(Normal).Mode = FlexibleLoadMode.Optimize;
        await house.RunUntilAsync(() => house.Chargers[Normal].Situation.IsPaused);
        await house.RunAsync(5);

        // Act
        house.GetLoad(Normal).Mode = FlexibleLoadMode.Normal;
        if (isHostDown)
        {
            house.Start();
        }

        await house.RunAsync(40);

        // Assert
        Assert.Equal((false, false), (house.Chargers[Normal].Situation.IsPaused, house.Chargers[Other].Situation.IsPaused));
        Assert.Equal(16, house.Chargers.Values.Sum(charger => charger.Situation.Current));
    }

    /// <summary>The other car charges at once, also without sun.</summary>
    private static ControlledHouse CreateHouse()
    {
        var house = new ControlledHouse(Normal, Other);
        house.SetCable(16m);
        (house.GetLoad(Normal).Mode, house.GetLoad(Other).Mode) = (FlexibleLoadMode.Normal, FlexibleLoadMode.Fast);
        return house;
    }

    private static void SetPaused(ControlledHouse house, string name, bool isPaused) =>
        house.Chargers[name].Situation = house.Chargers[name].Situation with { IsPaused = isPaused };

    private static void SetPluggedIn(ControlledHouse house, string name, bool isPluggedIn) =>
        house.Chargers[name].Situation = house.Chargers[name].Situation with { IsPluggedIn = isPluggedIn };
}
