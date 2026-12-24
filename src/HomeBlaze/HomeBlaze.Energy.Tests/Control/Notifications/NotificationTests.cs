using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Configuration.Notifications;
using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Control.Notices;
using HomeBlaze.Energy.Control.Notifications;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Results;
using HomeBlaze.Energy.Tests.Testing;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HomeBlaze.Energy.Tests.Control.Notifications;

/// <summary>The messages to the owner while the real control runs a house.</summary>
public partial class NotificationTests
{
    [Fact]
    public async Task WhenTheGridMeterIsGoneForLong_ThenTheOwnerGetsOneMessageAndOneWhenItIsBack()
    {
        // Arrange
        await using var house = await StartAsync();
        var phone = AddPhone(house);

        // Act: after 3 min the cars charge at once, and after 10 more the owner should know it.
        house.IsGridReachable = false;
        await house.RunAsync(12);
        Assert.Equal(ControlState.DataMissing, house.Manager.Control);
        Assert.Empty(phone.Messages);
        await house.RunAsync(120);

        // Assert
        Assert.Equal(
            "The energy manager does not know how much solar power is left over. Grid meter 1 is offline. Until this is solved, your cars charge at once, also from "
            + "the grid.",
            Assert.Single(phone.Messages));
        Assert.Equal((EnergyTestHost.ManagerName, NotificationPriority.Normal), (phone.Last.Title, phone.Last.Priority));

        // Act: it comes back for a moment and then for good.
        await RunWithGridAsync(house, 5);
        house.IsGridReachable = false;
        await house.RunAsync(30);
        Assert.Single(phone.Messages);
        await RunWithGridAsync(house, 60);

        // Assert
        Assert.Equal("The missing values are back. The energy manager controls your wallboxes again.", phone.Last.Message);
        Assert.Equal((2, NotificationPriority.Low), (phone.Messages.Length, phone.Last.Priority));

        // Act: again on the same day.
        house.IsGridReachable = false;
        await house.RunAsync(60);

        // Assert
        Assert.Equal(2, phone.Messages.Length);

        // Act: the owner believes that all is well, but it lasts for 3 h.
        await house.RunAsync(110);
        Assert.Equal(2, phone.Messages.Length);
        await house.RunAsync(20);

        // Assert
        Assert.Equal(3, phone.Messages.Length);
        Assert.Matches(@"also from the grid\. This has happened 2 times since .+\.$", phone.Last.Message);

        // Act
        await house.RunAsync(24 * 60);
        Assert.Equal(3, phone.Messages.Length);
        await RunWithGridAsync(house, 20);

        // Assert
        Assert.Equal((4, "The missing values are back. The energy manager controls your wallboxes again."), (phone.Messages.Length, phone.Last.Message));
    }

    [Fact]
    public async Task WhenTheGridMeterComesAndGoes_ThenTheOwnerGetsTwoMessagesADay()
    {
        // Arrange
        await using var house = await StartAsync();
        var phone = AddPhone(house);

        // Act: for three days, about 53 times a day.
        for (var end = house.Now.AddDays(3); house.Now < end;)
        {
            house.IsGridReachable = false;
            await house.RunAsync(15);
            await RunWithGridAsync(house, 12);
        }

        // Assert
        Assert.Equal(3, phone.Messages.Count(message => message.StartsWith("The missing values are back.", StringComparison.Ordinal)));
        var problems = phone.Messages.Where(message => message.StartsWith("The energy manager does not know", StringComparison.Ordinal)).ToArray();
        Assert.Equal(3, problems.Length);
        Assert.DoesNotContain("This has happened", problems[0], StringComparison.Ordinal);
        Assert.All(problems[1..], message => Assert.Matches(@" This has happened 5\d times since yesterday at ", message));
    }

    [Fact]
    public async Task WhenAnOutageComesAgainAfterQuietDays_ThenTheMessageDoesNotCountTheLastOne()
    {
        // Arrange
        await using var house = await StartAsync();
        var phone = AddPhone(house);

        // Act: the one of the evening is not told.
        foreach (var minutes in new[] { 8 * 60, 50 * 60, 60 })
        {
            house.IsGridReachable = false;
            await house.RunAsync(20);
            await RunWithGridAsync(house, minutes);
        }

        // Assert
        Assert.Equal(4, phone.Messages.Length);
        Assert.DoesNotContain(phone.Messages, message => message.Contains("This has happened", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheEndCannotBeTold_ThenItIsTriedAgain()
    {
        // Arrange
        await using var house = await StartAsync();
        var phone = AddPhone(house);
        house.IsGridReachable = false;
        await house.RunAsync(20);
        Assert.Single(phone.Messages);

        // Act
        phone.IsReachable = false;
        await RunWithGridAsync(house, 30);
        Assert.InRange(phone.AttemptCount, 3, 5);
        phone.IsReachable = true;
        await house.RunAsync(60);

        // Assert
        Assert.Equal((2, "The missing values are back. The energy manager controls your wallboxes again."), (phone.Messages.Length, phone.Last.Message));
    }

    [Fact]
    public async Task WhenItHappensAgainBeforeTheEndIsTold_ThenTheEndIsNotTold()
    {
        // Arrange
        await using var house = await StartAsync();
        var phone = AddPhone(house);
        house.IsGridReachable = false;
        await house.RunAsync(20);
        phone.IsReachable = false;
        await RunWithGridAsync(house, 12);

        // Act
        house.IsGridReachable = false;
        await house.RunAsync(10);
        phone.IsReachable = true;
        await house.RunAsync(120);

        // Assert
        Assert.Single(phone.Messages);

        // Act
        await house.RunAsync(24 * 60);

        // Assert
        Assert.Equal(2, phone.Messages.Length);
        Assert.Contains(" This has happened 2 times since ", phone.Last.Message, StringComparison.Ordinal);

        // Act
        await RunWithGridAsync(house, 30);

        // Assert
        Assert.StartsWith("The missing values are back.", phone.Last.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheStateCannotBeSaved_ThenTheOwnerGetsAMessage()
    {
        // Arrange: without sun, the car should be paused.
        await using var house = new ControlledHouse { CanSave = false };
        Connect(house);
        var phone = AddPhone(house);

        // Act: it is tried again every 10 min.
        await house.RunAsync(90);

        // Assert
        Assert.Equal(
            $"Car: {ControlTexts.SavingFailed}",
            Assert.Single(phone.Messages));

        // Act
        house.CanSave = true;
        await house.RunAsync(60);

        // Assert
        Assert.Equal((2, "The energy manager controls Car again."), (phone.Messages.Length, phone.Last.Message));
    }

    [Theory]
    [InlineData(LoadControlState.Steering, LoadReasonKind.WaitingForSurplus, "It charges when there is enough solar power.")]
    [InlineData(LoadControlState.Steering, LoadReasonKind.OnSurplus, "It charges with your solar power.")]
    [InlineData(LoadControlState.Steering, LoadReasonKind.BelowMinimumLevel, "It charges at once, because it is below its minimum level.")]
    [InlineData(LoadControlState.Steering, LoadReasonKind.UnknownLevel, "It charges at once, because its charge level is not known.")]
    [InlineData(LoadControlState.Steering, LoadReasonKind.KeptAtMinimum, "It charges slowly, and faster with enough solar power.")]
    [InlineData(LoadControlState.Steering, LoadReasonKind.LimitedByCircuit, "The shared cable has no room for more.")]
    [InlineData(LoadControlState.NotControlled, LoadReasonKind.Normal, "It charges at once.")]
    [InlineData(LoadControlState.KeptOff, LoadReasonKind.SwitchedOff, "It does not charge, because the wallbox is set to \"Never charge\" in the energy manager.")]
    [InlineData(LoadControlState.NotControlled, null, "The energy manager does not control the wallbox now.")]
    [InlineData(LoadControlState.Refused, null, "The energy manager does not control the wallbox now.")]
    public async Task WhenACarIsPluggedIn_ThenTheMessageSaysWhatItReallyDoes(LoadControlState control, LoadReasonKind? reason, string expectedText)
    {
        // Arrange
        await using var house = await StartAsync();
        (house.Load.Control, house.Load.ControlReason) = (control, reason);
        var incident = new Incident(IncidentKind.PluggedIn, "Car", house.Now, details: null, TimeSpan.Zero);

        // Act
        var text = IncidentTexts.Create(incident, house.Manager, house.Load);

        // Assert
        Assert.EndsWith($". {expectedText}", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, "It waits, because a value that the energy manager needs is missing.")]
    [InlineData(4140, "It charges slowly, because a value that the energy manager needs is missing.")]
    public async Task WhenACarIsPluggedInWhileAMeterIsMissing_ThenTheMessageSaysWhyItIsHeldBack(int requestedPower, string expectedText)
    {
        // Arrange
        await using var house = await StartAsync();
        (house.Load.Control, house.Load.ControlReason, house.Load.RequestedPower) = (LoadControlState.Steering, null, requestedPower);
        var incident = new Incident(IncidentKind.PluggedIn, "Car", house.Now, details: null, TimeSpan.Zero);

        // Act
        var text = IncidentTexts.Create(incident, house.Manager, house.Load);

        // Assert
        Assert.EndsWith($". {expectedText}", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "It gets more as soon as another car needs less.")]
    [InlineData(false, "It cannot get more.")]
    public async Task WhenTheCableIsFull_ThenTheMessageOnlyNamesAnotherCarWhenThereIsOne(bool hasOtherCar, string expectedText)
    {
        // Arrange
        await using var house = await StartAsync("Garage", "Carport");
        house.SetCable(10);
        house.Chargers["Carport"].Situation = house.Chargers["Carport"].Situation with { IsPluggedIn = hasOtherCar };
        await house.RunAsync(3);
        var incident = new Incident(IncidentKind.NoRoom, "Garage", house.Now, details: null, TimeSpan.Zero);

        // Act
        var text = IncidentTexts.Create(incident, house.Manager, house.GetLoad("Garage"));

        // Assert
        Assert.Contains(expectedText, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheCarLeavesWhileTheStateCannotBeSaved_ThenTheOwnerStillGetsTheEnd()
    {
        // Arrange
        await using var house = new ControlledHouse { CanSave = false };
        Connect(house);
        var phone = AddPhone(house);
        await house.RunUntilAsync(() => phone.Messages.Length > 0);

        // Act
        await ReplaceCarAsync(house);
        Assert.Contains(house.Events, entry => entry.Kind == ControlEventKind.Unplugged);
        house.CanSave = true;
        await house.RunAsync(120);

        // Assert
        Assert.Equal(LoadControlState.Steering, house.Load.Control);
        Assert.Equal((2, "The energy manager controls Car again."), (phone.Messages.Length, phone.Last.Message));
    }

    [Fact]
    public async Task WhenTheGridMeterIsBackWithinTheUsualTime_ThenThereIsNoMessage()
    {
        // Arrange
        await using var house = await StartAsync();
        var phone = AddPhone(house);

        // Act
        for (var outage = 0; outage < 5; outage++)
        {
            house.IsGridReachable = false;
            await house.RunAsync(10);
            Assert.Equal(ControlState.DataMissing, house.Manager.Control);
            await RunWithGridAsync(house, 20);
        }

        // Assert
        Assert.Equal(0, phone.AttemptCount);
    }

    [Fact]
    public async Task WhenTheLoadsDoDifferentThingsWithoutData_ThenTheMessageNamesThem()
    {
        // Arrange
        await using var house = await StartAsync("Garage", "Carport", "Yard");
        house.GetLoad("Carport").WhenDataMissing = WhenDataMissing.Off;
        house.GetLoad("Yard").Mode = FlexibleLoadMode.Normal;
        var phone = AddPhone(house);

        // Act
        house.IsGridReachable = false;
        await house.RunAsync(20);

        // Assert
        Assert.Contains("cars at Garage charge at once, also from the grid, cars at Carport do not charge.", Assert.Single(phone.Messages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheInternetIsGone_ThenTheMessageComesLaterOrNotAtAll()
    {
        // Arrange: the phone needs the same connection as the meter.
        await using var house = await StartAsync();
        var phone = AddPhone(house);
        (house.IsGridReachable, phone.IsReachable) = (false, false);

        // Act
        await house.RunAsync(240);

        // Assert: after 13, 18, 28, 48, 88, 148 and 208 min.
        Assert.Equal(7, phone.AttemptCount);

        // Act: what is solved before anybody knows it is not told.
        phone.IsReachable = true;
        await RunWithGridAsync(house, 30);

        // Assert
        Assert.Empty(phone.Messages);

        // Act: the next time, the phone is back first.
        (house.IsGridReachable, phone.IsReachable) = (false, false);
        await house.RunAsync(15);
        phone.IsReachable = true;
        await house.RunAsync(5);

        // Assert
        Assert.Single(phone.Messages);
    }

    [Fact]
    public async Task WhenTheSettingsAreWrong_ThenTheMessageSaysItWithoutPaths()
    {
        // Arrange
        await using var house = await StartAsync();
        var phone = AddPhone(house);

        // Act
        house.Load.Phases = 2;
        await house.RunAsync(60);

        // Assert
        Assert.Equal(ControlState.Error, house.Manager.Control);
        Assert.Equal(
            ControlTexts.InvalidConfiguration(house.Manager),
            Assert.Single(phone.Messages));

        // Act
        house.Load.Phases = 3;
        await house.RunAsync(15);

        // Assert
        Assert.Equal("The problem is solved. The energy manager controls your wallboxes again.", phone.Last.Message);
    }

    [Fact]
    public async Task WhenACarDoesNotStart_ThenTheOwnerGetsOneMessageADay()
    {
        // Arrange
        await using var house = await HandBackTests.StartWithPausedCarAsync();
        Connect(house);
        var phone = AddPhone(house);
        house.Charger.Situation = house.Charger.Situation with { WantsPower = false };

        // Act
        house.Production = 8000m;
        await house.RunAsync(60);

        // Assert
        Assert.StartsWith($"Car: {ControlTexts.DidNotStart}", Assert.Single(phone.Messages), StringComparison.Ordinal);

        // Act: the next car does the same, on the same day.
        await ReplaceCarAsync(house);
        house.Production = 0m;
        house.Charger.Situation = house.Charger.Situation with { WantsPower = true };
        await house.RunUntilAsync(() => house.Charger.Situation.IsPaused);
        house.Charger.Situation = house.Charger.Situation with { WantsPower = false };
        house.Production = 8000m;
        await house.RunAsync(60);

        // Assert
        Assert.Single(phone.Messages);

        // Act: it charges after all, and the car stays until the next day.
        house.Charger.Situation = house.Charger.Situation with { WantsPower = true };
        await house.RunAsync(24 * 60);

        // Assert
        Assert.Single(phone.Messages);
    }

    [Theory]
    [InlineData(ExternalChange.RespectUntilNotReady, "until the car is unplugged")]
    [InlineData(ExternalChange.RespectUntilModeChanged, "until you change how it charges")]
    [InlineData(ExternalChange.Override, null)]
    public async Task WhenSomebodyPausesTheCharger_ThenTheOwnerGetsOneMessage(ExternalChange setting, string? expectedText)
    {
        // Arrange
        await using var house = await StartAsync();
        house.Manager.NotifyAbout = NotificationTopics.Sessions;
        house.Load.ExternalChange = setting;
        house.Production = 8000m;
        await house.RunUntilAsync(() => house.Load.RequestedPower > 0m);
        await house.RunAsync(10);
        var phone = AddPhone(house);

        // Act
        house.Charger.Situation = house.Charger.Situation with { IsPaused = true };
        await house.RunAsync(60);

        // Assert
        Assert.Equal(expectedText is null ? 0 : 1, phone.Messages.Length);
        Assert.Contains(expectedText ?? string.Empty, string.Concat(phone.Messages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenSomebodyPausesTheCharger_ThenTheTopicProblemsDoesNotTellIt()
    {
        // Arrange
        await using var house = await StartAsync();
        house.Production = 8000m;
        await house.RunUntilAsync(() => house.Load.RequestedPower > 0m);
        await house.RunAsync(10);
        var phone = AddPhone(house);

        // Act
        house.Charger.Situation = house.Charger.Situation with { IsPaused = true };
        await house.RunAsync(60);

        // Assert
        Assert.Equal((LoadControlState.LeftToOwner, 0), (house.Load.Control, phone.AttemptCount));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAChargerWithACarCannotBeReached_ThenTheOwnerGetsOneMessageADay(bool isCloudThere)
    {
        // Arrange: either its cloud is gone, or the cloud does not reach the charger.
        await using var house = await StartAsync();
        var phone = AddPhone(house);
        var lostAt = house.Now;

        // Act
        SetReachable(house, isCloudThere, isReachable: false);
        await house.RunAsync(29);
        Assert.Empty(phone.Messages);
        await house.RunAsync(3);

        // Assert
        Assert.StartsWith("Car cannot be reached since ", Assert.Single(phone.Messages), StringComparison.Ordinal);
        Assert.InRange(GetTime(phone.Messages[0]), lostAt.AddMinutes(-2).TimeOfDay, lostAt.AddMinutes(1).TimeOfDay);

        // Act: back for a moment, and then for good although the car has left.
        SetReachable(house, isCloudThere, isReachable: true);
        await house.RunAsync(5);
        SetReachable(house, isCloudThere, isReachable: false);
        await house.RunAsync(120);
        Assert.Single(phone.Messages);
        SetReachable(house, isCloudThere, isReachable: true);
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false };
        await house.RunAsync(20);

        // Assert
        Assert.Equal((2, "Car can be reached again."), (phone.Messages.Length, phone.Last.Message));

        // Act: the next outage.
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = true };
        await house.RunAsync(10);
        SetReachable(house, isCloudThere, isReachable: false);
        await house.RunAsync(35);

        // Assert: not on the same day.
        Assert.Equal(2, phone.Messages.Length);

        static TimeSpan GetTime(string message) => DateTime.Parse(message["Car cannot be reached since ".Length..message.IndexOf(',', StringComparison.Ordinal)], CultureInfo.CurrentCulture).TimeOfDay;
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(240, false)]
    public async Task WhenTheOutageIsShortOrNoCarIsThere_ThenThereIsNoMessage(int minutes, bool isPluggedIn)
    {
        // Arrange
        await using var house = await StartAsync();
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = isPluggedIn };
        await house.RunAsync(10);
        var phone = AddPhone(house);

        // Act
        for (var outage = 0; outage < 3; outage++)
        {
            SetReachable(house, isCloudThere: false, isReachable: false);
            await house.RunAsync(minutes);
            SetReachable(house, isCloudThere: false, isReachable: true);
            await house.RunAsync(20);
        }

        // Assert
        Assert.Equal(0, phone.AttemptCount);
    }

    [Fact]
    public async Task WhenTheChargerRefusesCommands_ThenTheOwnerGetsOneMessageAndOneWhenItWorksAgain()
    {
        // Arrange
        await using var house = await StartAsync();
        var phone = AddPhone(house);
        house.Charger.Respond = _ => CommandResult.Failed;
        house.Production = 8000m;

        // Act: it is tried again every hour.
        await house.RunAsync(300);

        // Assert
        Assert.Contains("the car may stay paused", Assert.Single(phone.Messages), StringComparison.Ordinal);

        // Act
        house.Charger.Respond = _ => CommandResult.Accepted;
        await house.RunAsync(120);

        // Assert
        Assert.Equal((2, "Car accepts the commands of the energy manager again."), (phone.Messages.Length, phone.Last.Message));

        // Act: the same car again.
        house.Charger.Respond = _ => CommandResult.Failed;
        house.Production = 0m;
        await house.RunAsync(120);

        // Assert
        Assert.Equal(LoadControlState.Refused, house.Load.Control);
        Assert.Equal(2, phone.Messages.Length);
    }

    [Theory]
    [InlineData(NotificationTopics.Problems, 0)]
    [InlineData(NotificationTopics.Throttling, 1)]
    public async Task WhenTheCableIsFull_ThenTheTopicThrottlingTellsItOnce(NotificationTopics topics, int expectedCount)
    {
        // Arrange: one car gets all.
        await using var house = await StartAsync("Garage", "Carport");
        house.SetCable(10);
        house.GetLoad("Carport").Priority = 2;
        house.Manager.NotifyAbout = topics;
        var phone = AddPhone(house);

        // Act
        house.Production = 30_000m;
        await house.RunAsync(240);

        // Assert
        Assert.Equal(expectedCount, phone.Messages.Count(message => message.Contains("at Carport waits.", StringComparison.Ordinal)));
        Assert.True(phone.Messages.Length <= 2 * expectedCount);
    }

    [Fact]
    public async Task WhenTheCableIsFullAgainForHours_ThenItIsNotToldOnTheSameDay()
    {
        // Arrange
        await using var house = await StartAsync("Garage", "Carport");
        house.SetCable(10);
        house.GetLoad("Carport").Priority = 2;
        house.Manager.NotifyAbout = NotificationTopics.Throttling;
        var phone = AddPhone(house);
        house.Production = 30_000m;
        await house.RunUntilAsync(() => CountCarport() > 0);

        // Act: there is room for an hour, and then not for 5 h.
        house.SetCable(64);
        await house.RunAsync(60);
        Assert.NotEqual(LoadReasonKind.LimitedByCircuit, house.GetLoad("Carport").ControlReason);
        house.SetCable(10);
        await house.RunAsync(5 * 60);

        // Assert
        Assert.Equal((LoadReasonKind.LimitedByCircuit, 1), (house.GetLoad("Carport").ControlReason, CountCarport()));

        int CountCarport() => phone.Messages.Count(message => message.Contains("at Carport", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenSomebodyChangesTheLimit_ThenTheTopicThrottlingTellsIt()
    {
        // Arrange
        await using var house = await StartAsync();
        house.Manager.NotifyAbout = NotificationTopics.Throttling;
        house.Production = 12_000m;
        await house.RunAsync(60);
        var phone = AddPhone(house);

        // Act
        house.Charger.Situation = house.Charger.Situation with { Current = 8 };
        await house.RunAsync(60);

        // Assert
        Assert.Contains("does not go above it", Assert.Single(phone.Messages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenCarsComeAndGo_ThenTheTopicSessionsTellsIt()
    {
        // Arrange: a car that is there when the control begins was not plugged in now.
        await using var house = await StartAsync();
        house.Manager.NotifyAbout = NotificationTopics.Sessions;
        var phone = AddPhone(house);
        await house.RunAsync(60);
        Assert.Empty(phone.Messages);

        // Act: without history, the results never know how much it has charged.
        await ReplaceCarAsync(house);
        await house.RunAsync(60);

        // Assert
        Assert.Equal(
            [
                $"A car was plugged in at Car at {GetTime(ControlEventKind.PluggedIn)}. It charges when there is enough solar power.",
                $"The car at Car was unplugged at {GetTime(ControlEventKind.Unplugged)}."
            ],
            phone.Messages);
        Assert.Equal(NotificationPriority.Low, phone.Last.Priority);

        string GetTime(ControlEventKind kind) => house.Events.Last(entry => entry.Kind == kind).Time.ToString("t", CultureInfo.CurrentCulture);
    }

    [Fact]
    public async Task WhenTheResultsContainTheSession_ThenTheMessageSaysWhatTheCarHasGot()
    {
        // Arrange: 22.08 kWh, the last hour of it with 7.5 kW from the sun.
        await using var house = await StartAsync();
        house.Manager.NotifyAbout = NotificationTopics.Sessions;
        var phone = AddPhone(house);
        var results = new ConstructedHouse(24).SetBaseLoad(0, 24, 500).SetPv(9, 10, 8000).AddCar(1, 8, 20, 22080m).Run().Results;

        // Act: the results of the session before are no help.
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false };
        await house.RunUntilAsync(() => house.Events.Exists(entry => entry.Kind == ControlEventKind.Unplugged));
        house.Manager.Comparison = Create(house.Now.AddHours(-5));
        await house.RunAsync(8);
        Assert.Empty(phone.Messages);
        house.Manager.Comparison = Create(house.Now.AddMinutes(-9));
        await house.RunAsync(60);

        // Assert
        Assert.EndsWith($". It has charged {22.1m:0.0} kWh, 34 % of it directly from the sun.", Assert.Single(phone.Messages), StringComparison.Ordinal);

        SimulationComparison Create(DateTimeOffset unpluggedAt) =>
            results with { Sessions = [results.Sessions[0] with { LoadId = "Car", UnpluggedAt = unpluggedAt }] };
    }

    [Fact]
    public async Task WhenTheOwnerSwitchesTheControlOff_ThenNothingIsTold()
    {
        // Arrange
        await using var house = await StartAsync();
        var phone = AddPhone(house);
        house.IsGridReachable = false;
        await house.RunAsync(5);

        // Act
        house.Manager.IsEnabled = false;
        await house.RunAsync(60);

        // Assert
        Assert.Equal((ControlState.Off, 0), (house.Manager.Control, phone.AttemptCount));

        // Act: the next time he knows about it when he switches it off, and the meter is back when he switches it on.
        house.Manager.IsEnabled = true;
        await house.RunAsync(30);
        house.Manager.IsEnabled = false;
        await RunWithGridAsync(house, 30);
        house.Manager.IsEnabled = true;
        await house.RunAsync(60);

        // Assert
        Assert.Single(phone.Messages);
    }

    [Fact]
    public async Task WhenTargetsAreConfigured_ThenOnlyTheyGetMessages()
    {
        // Arrange: one of them does not exist anymore.
        await using var house = await StartAsync();
        var (phone, other) = (AddPhone(house), AddPhone(house, "Other"));
        house.Manager.NotificationTargets = ["/Phone", "/Gone"];

        // Act
        house.IsGridReachable = false;
        await house.RunAsync(60);

        // Assert
        Assert.Equal((1, 0), (phone.Messages.Length, other.AttemptCount));
    }

    [Fact]
    public async Task WhenOneRecipientFails_ThenTheOthersGetTheMessageOnce()
    {
        // Arrange
        await using var house = await StartAsync();
        var (phone, other) = (AddPhone(house), AddPhone(house, "Other"));
        other.IsReachable = false;

        // Act
        house.IsGridReachable = false;
        await house.RunAsync(60);

        // Assert
        Assert.Equal((1, 1), (phone.Messages.Length, other.AttemptCount));
    }

    [GeneratedRegex(@"/\w")]
    internal static partial Regex PathRegex();

    private static async Task<ControlledHouse> StartAsync(params string[] chargers)
    {
        var house = new ControlledHouse(chargers);
        Connect(house);
        await house.RunAsync(20);
        return house;
    }

    private static void Connect(ControlledHouse house)
    {
        house.Notifications = new ManagerNotifications(house.Manager, house.Host.Logger);
        var stepped = house.Stepped;
        house.Stepped = () =>
        {
            stepped?.Invoke();
            foreach (var message in house.Host.Root.Children.Values.OfType<TestRecipient>().SelectMany(recipient => recipient.Messages))
            {
                Assert.DoesNotMatch(PathRegex(), message);
                Assert.DoesNotContain("  ", message, StringComparison.Ordinal);
            }
        };
    }

    private static TestRecipient AddPhone(ControlledHouse house, string name = "Phone")
    {
        var phone = new TestRecipient();
        house.Host.Add(name, phone);
        return phone;
    }

    private static async Task RunWithGridAsync(ControlledHouse house, double minutes)
    {
        house.IsGridReachable = true;
        await house.RunAsync(minutes);
    }

    private static void SetReachable(ControlledHouse house, bool isCloudThere, bool isReachable)
    {
        house.Charger.IsReachable = isReachable || isCloudThere;
        house.Charger.Situation = house.Charger.Situation with { IsOffline = !isReachable && isCloudThere };
    }

    private static async Task ReplaceCarAsync(ControlledHouse house)
    {
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = false, IsPaused = false };
        await house.RunAsync(5);
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = true };
        await house.RunAsync(5);
    }
}
