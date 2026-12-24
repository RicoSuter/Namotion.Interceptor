using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Simulation.Recording;
using HomeBlaze.Energy.Simulation.Recording.Sources;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.RealManager;

/// <summary>What the history tells about a car that a real energy manager has steered. The car is there from 08:00 to 12:00.</summary>
public class RecordedRequestTests
{
    private static readonly DateTimeOffset Start = RandomDays.Start;

    [Theory]
    [InlineData(4140, 4140, 4140, false)]
    [InlineData(4100, 4140, 4100, false)]
    [InlineData(4300, 4140, 4300, false)]
    [InlineData(3600, 4140, 3600, true)]
    public async Task WhenTheCarDrawsWhatItIsAskedFor_ThenItMayBeAbleToDrawMore(int power, int? requestedPower, int expectedPower, bool isKnown)
    {
        // Arrange
        var house = CreateHouse().Record("/Request", At(8), requestedPower);
        house.Record("/Car/Power", At(8), power).Record("/Car/Power", At(11), 0m);

        // Act
        var session = (await ReadAsync(house)).Sessions.Single();

        // Assert
        Assert.Equal((expectedPower, isKnown), (session.MaximumPower, session.IsMaximumPowerKnown));
    }

    [Theory]
    [InlineData(LoadControlState.NotControlled, true)]
    [InlineData(LoadControlState.GivingBack, false)]
    [InlineData(LoadControlState.LeftToOwner, true)]
    [InlineData(LoadControlState.Refused, false)]
    [InlineData(LoadControlState.TakingOver, false)]
    [InlineData(LoadControlState.Steering, false)]
    [InlineData(null, false)]
    public async Task WhenAnActiveManagerAskedForNothing_ThenTheCarWasOnlyFreeWhenItsStateSaysSo(LoadControlState? state, bool isFree)
    {
        foreach (var isOther in new[] { false, true })
        {
            // Arrange: no state is known after the load was renamed. The car charges for an hour and then draws nothing for three. The mode of the own load
            // says nothing about what another manager did.
            var house = CreateHouse().RecordPluggedIn("/IsControlling", At(1), !isOther).RecordPluggedIn("/Other/IsControlling", At(1), isOther)
                .RecordName<FlexibleLoadMode>("/Mode", At(1), isOther ? FlexibleLoadMode.Normal : FlexibleLoadMode.Optimize)
                .RecordName(isOther ? "/Other/Control" : "/Control", At(1), state)
                .RecordName<LoadControlState>(isOther ? "/Control" : "/Other/Control", At(1), LoadControlState.NotControlled);
            house.Record("/Car/Power", At(8), 4140m).Record("/Car/Power", At(9), 0m);

            // Act
            var timeline = await ReadAsync(house);

            // Assert
            Assert.Equal((4140m, isFree), (timeline.Sessions.Single().MaximumPower, timeline.Sessions.Single().IsMaximumPowerKnown));
            Assert.Equal(!isFree, timeline.IsHeldOff(0, 10 * 120));
            Assert.Null(timeline.GetRequestedPower(0, 10 * 120));
        }
    }

    [Theory]
    [InlineData(4140, 4140, false)]
    [InlineData(7360, 7360, true)]
    public async Task WhenTheChargerIsGivenBackForAShortTime_ThenItMayStillHoldTheLastLimit(int powerAfterwards, int expectedPower, bool isKnown)
    {
        // Arrange: held at 4.14 kW, with 3 min of giving back in between. Later the car is left alone.
        var (givenBackAt, steeredAt, freeAt) = (At(10), At(10) + TimeSpan.FromMinutes(3), At(11));
        var house = CreateHouse().RecordName<LoadControlState>("/Control", At(8), LoadControlState.Steering).Record("/Request", At(8), 4140m)
            .RecordName<LoadControlState>("/Control", givenBackAt, LoadControlState.GivingBack).Record("/Request", givenBackAt, null)
            .RecordName<LoadControlState>("/Control", steeredAt, LoadControlState.Steering).Record("/Request", steeredAt, 4140m);
        if (isKnown)
        {
            house.RecordName<LoadControlState>("/Control", freeAt, LoadControlState.NotControlled).Record("/Request", freeAt, null);
        }

        house.Record("/Car/Power", At(8), 4140m).Record("/Car/Power", freeAt, powerAfterwards).Record("/Car/Power", At(12), 0m);

        // Act
        var session = (await ReadAsync(house)).Sessions.Single();

        // Assert
        Assert.Equal((expectedPower, isKnown), (session.MaximumPower, session.IsMaximumPowerKnown));
    }

    [Fact]
    public async Task WhenNoManagerWasActive_ThenTheCarWasFree()
    {
        // Arrange
        var house = CreateHouse().RecordPluggedIn("/IsControlling", At(1), false);
        house.Record("/Car/Power", At(8), 4140m).Record("/Car/Power", At(9), 0m);

        // Act
        var timeline = await ReadAsync(house);

        // Assert
        Assert.True(timeline.Sessions.Single().IsMaximumPowerKnown);
        Assert.False(timeline.IsHeldOff(0, 10 * 120));
    }

    [Fact]
    public async Task WhenTheCarCouldDrawWhatItWantsForAShortTime_ThenThisIsItsMaximumPower()
    {
        // Arrange: asked for 4.14 kW, for 10 min for 11.04 kW, and then for 4.14 kW again.
        var house = CreateHouse().Record("/Request", At(8), 4140m).Record("/Request", At(9), 11040m).Record("/Request", At(9) + TimeSpan.FromMinutes(10), 4140m);
        house.Record("/Car/Power", At(8), 4140m).Record("/Car/Power", At(9), 7360m).Record("/Car/Power", At(9) + TimeSpan.FromMinutes(10), 4140m)
            .Record("/Car/Power", At(11), 0m);

        // Act
        var session = (await ReadAsync(house)).Sessions.Single();

        // Assert: the average of 15 min would be less.
        Assert.Equal((7360m, true), (session.MaximumPower, session.IsMaximumPowerKnown));
    }

    [Fact]
    public async Task WhenTheControlHasEnded_ThenWhatWasAskedBeforeDoesNotCountAnymore()
    {
        // Arrange: the control ends a moment before the load shows it.
        var house = CreateHouse().Record("/Request", At(8), 4140m).RecordName<LoadReasonKind>("/Reason", At(8), LoadReasonKind.OnSurplus)
            .RecordName<FlexibleLoadMode>("/Mode", At(7), FlexibleLoadMode.Optimize);
        house.RecordPluggedIn("/IsControlling", At(9), false).Record("/Request", At(9) + TimeSpan.FromSeconds(31), null);

        // Act
        var timeline = await ReadAsync(house);

        // Assert
        var (before, after) = (9 * 120 - 1, 9 * 120);
        Assert.Equal((true, 4140m, LoadReasonKind.OnSurplus), (timeline.IsControlling(before), timeline.GetRequestedPower(0, before), timeline.GetReason(0, before)));
        Assert.Equal((false, (decimal?)null, (LoadReasonKind?)null), (timeline.IsControlling(after), timeline.GetRequestedPower(0, after), timeline.GetReason(0, after)));
        Assert.Equal((null, FlexibleLoadMode.Optimize), (timeline.GetMode(0, 0), timeline.GetMode(0, after)));
    }

    [Fact]
    public async Task WhenNothingIsRecordedAboutTheControl_ThenNothingIsKnown()
    {
        // Arrange: a name that no version knows, and no values.
        var house = new RecordedHouse(Start.AddHours(-1), Start.AddHours(14)).Record("/Mode", Start, "Boost", typeof(string));

        // Act
        var timeline = await ReadAsync(house);

        // Assert
        Assert.Equal((null, null, null, null), (timeline.IsControlling(5), timeline.GetMode(0, 5), timeline.GetRequestedPower(0, 5), timeline.GetReason(0, 5)));
    }

    private static DateTimeOffset At(double hour) => Start.AddHours(hour);

    private static RecordedHouse CreateHouse() => new RecordedHouse(Start.AddHours(-1), Start.AddHours(14))
        .Record("/Grid", Start, 500m)
        .Record("/Car/Power", Start, 0m)
        .RecordPluggedIn("/Car/IsPluggedIn", Start, false)
        .RecordPluggedIn("/Car/IsPluggedIn", At(8), true)
        .RecordPluggedIn("/Car/IsPluggedIn", At(12), false)
        .RecordPluggedIn("/IsControlling", Start, true);

    private static Task<HouseTimeline> ReadAsync(RecordedHouse house)
    {
        var charger = new RecordedCharger("Car", "/Car/Power", "/Car/IsPluggedIn", TimeSpan.FromMinutes(2)) { Control = new("/Mode", "/Request", "/Reason", "/Control") };
        var sources = new RecordedSources([new("/Grid", false)], [], false, [], [charger])
        {
            IsControllingPath = "/IsControlling",
            OtherManagers = [new("Car", "/Other/IsControlling", "/Other/Request", "/Other/Reason", "/Other/Control")]
        };
        return house.ReadAsync(sources, Start, At(13));
    }
}
