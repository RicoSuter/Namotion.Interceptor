using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services;
using HueApi.Models;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Xunit;
using ButtonState = HomeBlaze.Abstractions.Inputs.ButtonState;

namespace Namotion.Devices.Philips.Hue.Tests;

public class HueButtonStateTests
{
    [Theory]
    [InlineData(ButtonEvent.initial_press, ButtonState.Down)]
    [InlineData(ButtonEvent.repeat, ButtonState.Repeat)]
    [InlineData(ButtonEvent.short_release, ButtonState.Release)]
    [InlineData(ButtonEvent.long_release, ButtonState.LongRelease)]
    [InlineData(ButtonEvent.double_short_release, ButtonState.Release)]
    public void WhenEventType_ThenGetButtonStateReturnsExpected(ButtonEvent eventType, ButtonState expectedState)
    {
        // Act
        var result = HueButton.GetButtonState(eventType);

        // Assert
        Assert.Equal(expectedState, result);
    }

    [Fact]
    public void WhenInitialPress_ThenStateIsDown()
    {
        // Arrange
        var initialTimestamp = DateTimeOffset.UtcNow.AddSeconds(-10);
        var buttonResource = TestHelpers.CreateButtonResource(null);
        var buttonDevice = TestHelpers.CreateButtonDevice([buttonResource]);
        var button = buttonDevice.Buttons[0];

        // Act - update with initial_press event at a new timestamp
        var pressTimestamp = DateTimeOffset.UtcNow;
        var updatedResource = TestHelpers.CreateButtonResource(ButtonEvent.initial_press, pressTimestamp);
        updatedResource.Id = buttonResource.Id; // keep same ID for matching
        button.Update(updatedResource);

        // Assert
        Assert.Equal(ButtonState.Down, button.ButtonState);
    }

    [Fact]
    public void WhenRepeat_ThenStateIsRepeat()
    {
        // Arrange
        var buttonResource = TestHelpers.CreateButtonResource(null);
        var buttonDevice = TestHelpers.CreateButtonDevice([buttonResource]);
        var button = buttonDevice.Buttons[0];

        // First: set to Down via initial_press
        var pressTimestamp = DateTimeOffset.UtcNow;
        var pressResource = TestHelpers.CreateButtonResource(ButtonEvent.initial_press, pressTimestamp);
        pressResource.Id = buttonResource.Id;
        button.Update(pressResource);
        Assert.Equal(ButtonState.Down, button.ButtonState);

        // Act - update with repeat event at a new timestamp
        var repeatTimestamp = pressTimestamp.AddMilliseconds(500);
        var repeatResource = TestHelpers.CreateButtonResource(ButtonEvent.repeat, repeatTimestamp);
        repeatResource.Id = buttonResource.Id;
        button.Update(repeatResource);

        // Assert
        Assert.Equal(ButtonState.Repeat, button.ButtonState);
    }

    [Fact]
    public void WhenShortRelease_ThenResetsToNone()
    {
        // Arrange
        var buttonResource = TestHelpers.CreateButtonResource(null);
        var buttonDevice = TestHelpers.CreateButtonDevice([buttonResource]);
        var button = buttonDevice.Buttons[0];

        // First: set to Down via initial_press
        var pressTimestamp = DateTimeOffset.UtcNow;
        var pressResource = TestHelpers.CreateButtonResource(ButtonEvent.initial_press, pressTimestamp);
        pressResource.Id = buttonResource.Id;
        button.Update(pressResource);

        // Act - update with short_release
        var releaseTimestamp = pressTimestamp.AddMilliseconds(200);
        var releaseResource = TestHelpers.CreateButtonResource(ButtonEvent.short_release, releaseTimestamp);
        releaseResource.Id = buttonResource.Id;
        button.Update(releaseResource);

        // Assert - Release resets to None after processing
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Fact]
    public void WhenLongRelease_ThenResetsToNone()
    {
        // Arrange
        var buttonResource = TestHelpers.CreateButtonResource(null);
        var buttonDevice = TestHelpers.CreateButtonDevice([buttonResource]);
        var button = buttonDevice.Buttons[0];

        // First: set to Down via initial_press
        var pressTimestamp = DateTimeOffset.UtcNow;
        var pressResource = TestHelpers.CreateButtonResource(ButtonEvent.initial_press, pressTimestamp);
        pressResource.Id = buttonResource.Id;
        button.Update(pressResource);

        // Act - update with long_release
        var releaseTimestamp = pressTimestamp.AddSeconds(2);
        var releaseResource = TestHelpers.CreateButtonResource(ButtonEvent.long_release, releaseTimestamp);
        releaseResource.Id = buttonResource.Id;
        button.Update(releaseResource);

        // Assert - LongRelease resets to None after processing
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Fact]
    public void WhenRepeat_ThenDoesNotResetToNone()
    {
        // Arrange
        var buttonResource = TestHelpers.CreateButtonResource(null);
        var buttonDevice = TestHelpers.CreateButtonDevice([buttonResource]);
        var button = buttonDevice.Buttons[0];

        // First: set to Down via initial_press
        var pressTimestamp = DateTimeOffset.UtcNow;
        var pressResource = TestHelpers.CreateButtonResource(ButtonEvent.initial_press, pressTimestamp);
        pressResource.Id = buttonResource.Id;
        button.Update(pressResource);

        // Act - update with repeat
        var repeatTimestamp = pressTimestamp.AddMilliseconds(500);
        var repeatResource = TestHelpers.CreateButtonResource(ButtonEvent.repeat, repeatTimestamp);
        repeatResource.Id = buttonResource.Id;
        button.Update(repeatResource);

        // Assert - Repeat stays as Repeat (does NOT reset to None)
        Assert.Equal(ButtonState.Repeat, button.ButtonState);
    }

    [Fact]
    public void WhenDuplicateRepeat_ThenStateNotChanged()
    {
        // Arrange
        var buttonResource = TestHelpers.CreateButtonResource(null);
        var buttonDevice = TestHelpers.CreateButtonDevice([buttonResource]);
        var button = buttonDevice.Buttons[0];

        // First: set to Down, then Repeat
        var pressTimestamp = DateTimeOffset.UtcNow;
        var pressResource = TestHelpers.CreateButtonResource(ButtonEvent.initial_press, pressTimestamp);
        pressResource.Id = buttonResource.Id;
        button.Update(pressResource);

        var firstRepeatTimestamp = pressTimestamp.AddMilliseconds(500);
        var firstRepeatResource = TestHelpers.CreateButtonResource(ButtonEvent.repeat, firstRepeatTimestamp);
        firstRepeatResource.Id = buttonResource.Id;
        button.Update(firstRepeatResource);
        Assert.Equal(ButtonState.Repeat, button.ButtonState);

        // Act - send another repeat with a new timestamp
        // The duplicate repeat check: if newButtonState == Repeat AND ButtonState == Repeat, skip
        var secondRepeatTimestamp = firstRepeatTimestamp.AddMilliseconds(500);
        var secondRepeatResource = TestHelpers.CreateButtonResource(ButtonEvent.repeat, secondRepeatTimestamp);
        secondRepeatResource.Id = buttonResource.Id;
        button.Update(secondRepeatResource);

        // Assert - still Repeat but the duplicate was suppressed (no new event fired)
        // The state remains Repeat because the duplicate check prevents re-setting
        Assert.Equal(ButtonState.Repeat, button.ButtonState);
    }

    [Fact]
    public void WhenInitialization_ThenButtonStateRemainsNone()
    {
        // Arrange - the report a button is created with is its baseline, not a press
        var buttonResource = TestHelpers.CreateButtonResource(ButtonEvent.initial_press, DateTimeOffset.UtcNow);
        var buttonDevice = TestHelpers.CreateButtonDevice([buttonResource]);
        var button = buttonDevice.Buttons[0];

        // Assert
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Fact]
    public void WhenNoButtonReport_ThenInternalButtonStateIsNone()
    {
        // Arrange
        var buttonResource = TestHelpers.CreateButtonResource(null);
        var buttonDevice = TestHelpers.CreateButtonDevice([buttonResource]);
        var button = buttonDevice.Buttons[0];

        // Assert
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Theory]
    [InlineData(ButtonEvent.initial_press, null)]
    [InlineData(ButtonEvent.repeat, null)]
    [InlineData(ButtonEvent.short_release, 1)]
    [InlineData(ButtonEvent.long_release, 1)]
    [InlineData(ButtonEvent.double_short_release, 2)]
    public void WhenEventType_ThenGetPressCountReturnsExpected(ButtonEvent eventType, int? expectedPressCount)
    {
        // Act
        var result = HueButton.GetPressCount(eventType);

        // Assert
        Assert.Equal(expectedPressCount, result);
    }

    [Theory]
    [InlineData(ButtonEvent.short_release, 1)]
    [InlineData(ButtonEvent.double_short_release, 2)]
    public void WhenShortPressSequenceEnds_ThenReleaseEventHasItsPressCountAndStateResetsToNone(ButtonEvent eventType, int expectedPressCount)
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);

        var pressTimestamp = DateTimeOffset.UtcNow;
        Report(button, ButtonEvent.initial_press, pressTimestamp);

        // Act
        Report(button, eventType, pressTimestamp.AddMilliseconds(300));

        // Assert
        var releaseEvent = Assert.Single(events, e => e.ButtonState == ButtonState.Release);
        Assert.Equal(expectedPressCount, releaseEvent.PressCount);
        Assert.Equal(ButtonState.None, button.ButtonState);
        Assert.Null(button.PressCount);
    }

    [Fact]
    public void WhenAPressHeldLongIsReleased_ThenTheLongReleaseCarriesPressCountOne()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        int? pressCountDuringLongRelease = null;
        using var subscription = button.Subscribe(buttonEvent =>
        {
            events.Add(buttonEvent);
            if (buttonEvent.ButtonState == ButtonState.LongRelease)
            {
                pressCountDuringLongRelease = button.PressCount;
            }
        });

        var pressTimestamp = DateTimeOffset.UtcNow;
        Report(button, ButtonEvent.initial_press, pressTimestamp);

        // Act
        Report(button, ButtonEvent.long_release, pressTimestamp.AddSeconds(2));

        // Assert
        var longRelease = Assert.Single(events, e => e.ButtonState == ButtonState.LongRelease);
        Assert.Equal(1, longRelease.PressCount);
        Assert.Equal(1, pressCountDuringLongRelease);
        Assert.Equal(ButtonState.None, button.ButtonState);
        Assert.Null(button.PressCount);
    }

    [Fact]
    public void WhenTheSameDoubleShortReleaseIsReportedAgain_ThenOnlyOneReleaseEventIsEmitted()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);

        var pressTimestamp = DateTimeOffset.UtcNow;
        Report(button, ButtonEvent.initial_press, pressTimestamp);
        var releaseTimestamp = pressTimestamp.AddMilliseconds(300);

        // Act
        Report(button, ButtonEvent.double_short_release, releaseTimestamp);
        Report(button, ButtonEvent.double_short_release, releaseTimestamp);

        // Assert
        var releaseEvent = Assert.Single(events, e => e.ButtonState == ButtonState.Release);
        Assert.Equal(2, releaseEvent.PressCount);
    }

    [Fact]
    public void WhenDoubleShortReleaseFollowsAShortRelease_ThenTheDoublePressIsReported()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);

        var pressTimestamp = DateTimeOffset.UtcNow;
        Report(button, ButtonEvent.initial_press, pressTimestamp);
        Report(button, ButtonEvent.short_release, pressTimestamp.AddMilliseconds(200));

        // Act
        Report(button, ButtonEvent.double_short_release, pressTimestamp.AddMilliseconds(500));

        // Assert
        Assert.Equal(new[] { 1, 2 }, events.Where(e => e.ButtonState == ButtonState.Release).Select(e => e.PressCount));
        Assert.Equal(ButtonState.None, button.ButtonState);
        Assert.Null(button.PressCount);
    }

    [Fact]
    public void WhenAnOlderDoubleShortReleaseIsReportedAfterANewerPress_ThenItIsIgnored()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);

        var doublePressTimestamp = DateTimeOffset.UtcNow;
        Report(button, ButtonEvent.double_short_release, doublePressTimestamp);
        Report(button, ButtonEvent.initial_press, doublePressTimestamp.AddSeconds(1.8));
        Report(button, ButtonEvent.short_release, doublePressTimestamp.AddSeconds(2));

        // Act
        Report(button, ButtonEvent.double_short_release, doublePressTimestamp);

        // Assert
        Assert.Equal(new[] { 2, 1 }, events.Where(e => e.ButtonState == ButtonState.Release).Select(e => e.PressCount));
    }

    [Fact]
    public void WhenAShortReleaseFollowsAShortReleaseWithoutAnInitialPress_ThenBothReleasesAreEmitted()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);

        var firstReleaseTimestamp = DateTimeOffset.UtcNow;

        // Act
        Report(button, ButtonEvent.short_release, firstReleaseTimestamp);
        Report(button, ButtonEvent.short_release, firstReleaseTimestamp.AddSeconds(3));

        // Assert
        Assert.Equal(new[] { ButtonState.Release, ButtonState.Release }, events.Select(e => e.ButtonState));
        Assert.Equal(new[] { 1, 1 }, events.Select(e => e.PressCount));
    }

    [Fact]
    public void WhenTheBridgeClockMovesBackByMoreThanFiveMinutes_ThenTheFollowingPressesAreEmitted()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);

        ReportFromEventStream(button, ButtonEvent.short_release, new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero));
        var rebootedClock = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);

        // Act
        for (var index = 0; index < 3; index++)
        {
            ReportFromEventStream(button, ButtonEvent.short_release, rebootedClock.AddSeconds(index * 10));
        }

        // Assert
        Assert.Equal(4, events.Count(e => e.ButtonState == ButtonState.Release));
    }

    [Fact]
    public void WhenAnEventStreamReportIsOlderByLessThanFiveMinutes_ThenItIsIgnored()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);

        var releaseTimestamp = DateTimeOffset.UtcNow;
        ReportFromEventStream(button, ButtonEvent.short_release, releaseTimestamp);

        // Act
        ReportFromEventStream(button, ButtonEvent.short_release, releaseTimestamp.AddMinutes(-4));

        // Assert
        Assert.Single(events, e => e.ButtonState == ButtonState.Release);
    }

    [Fact]
    public void WhenAPollAppliesAReportMuchOlderThanTheLastOneFromTheEventStream_ThenItIsIgnored()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);

        var previousReleaseTimestamp = DateTimeOffset.UtcNow.AddHours(-1);
        ReportFromEventStream(button, ButtonEvent.short_release, previousReleaseTimestamp);
        ReportFromEventStream(button, ButtonEvent.short_release, DateTimeOffset.UtcNow);

        // Act - the poll read the bridge just before the newer press
        Report(button, ButtonEvent.short_release, previousReleaseTimestamp);

        // Assert
        Assert.Equal(2, events.Count(e => e.ButtonState == ButtonState.Release));
    }

    [Fact]
    public void WhenAPollAppliesAnOlderReportBeforeAnEventStreamUpdateWithoutAReport_ThenTheOlderReportIsNotEmittedAgain()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);

        var previousReleaseTimestamp = DateTimeOffset.UtcNow.AddMinutes(-10);
        ReportFromEventStream(button, ButtonEvent.short_release, previousReleaseTimestamp);
        ReportFromEventStream(button, ButtonEvent.short_release, DateTimeOffset.UtcNow);
        Report(button, ButtonEvent.short_release, previousReleaseTimestamp);

        // Act - an event stream update that changes another field of the button
        button.ApplyEventStreamUpdate(current => current);

        // Assert
        Assert.Equal(2, events.Count(e => e.ButtonState == ButtonState.Release));
    }

    [Fact]
    public void WhenAPollAppliesAnOlderReportThanTheEventStream_ThenThePolledResourceIsNotChanged()
    {
        // Arrange - a poll shares an unchanged resource with the following polls, so it must stay as the bridge returned it
        var button = CreateButton();
        var olderTimestamp = DateTimeOffset.UtcNow.AddMinutes(-10);
        var newerTimestamp = DateTimeOffset.UtcNow;
        ReportFromEventStream(button, ButtonEvent.short_release, newerTimestamp);
        var polledResource = TestHelpers.CreateButtonResource(ButtonEvent.initial_press, olderTimestamp);
        polledResource.Id = button.ResourceId;
        polledResource.Metadata = new() { ControlId = 3 };

        // Act
        button.Update(polledResource);

        // Assert
        Assert.Equal(olderTimestamp, polledResource.Button!.ButtonReport!.Updated);
        Assert.Equal(ButtonEvent.initial_press, polledResource.Button.ButtonReport.Event);
        Assert.NotSame(polledResource, button.ButtonResource);
        Assert.Equal(3, button.ButtonResource.Metadata!.ControlId);
        Assert.Equal(newerTimestamp, button.ButtonResource.Button!.ButtonReport!.Updated);
        Assert.Equal(newerTimestamp, button.ButtonChangeDate);
    }

    [Fact]
    public void WhenAPollAppliesTheFirstReportAfterAClockJumpBeforeTheEventStreamDeliversIt_ThenThePressIsStillEmitted()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);

        var releaseTimestamp = DateTimeOffset.UtcNow;
        var rebootedTimestamp = releaseTimestamp.AddDays(-1);
        ReportFromEventStream(button, ButtonEvent.short_release, releaseTimestamp);

        // Act
        Report(button, ButtonEvent.short_release, rebootedTimestamp);
        ReportFromEventStream(button, ButtonEvent.short_release, rebootedTimestamp);

        // Assert
        Assert.Equal(2, events.Count(e => e.ButtonState == ButtonState.Release));
    }

    [Fact]
    public void WhenAnUpdateArrivesAfterDispose_ThenItDoesNotThrowAndEmitsNothing()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<global::HomeBlaze.Abstractions.Inputs.ButtonEvent>();
        using var subscription = button.Subscribe(events.Add);
        button.Dispose();

        // Act
        var timestamp = DateTimeOffset.UtcNow;
        Report(button, ButtonEvent.short_release, timestamp);
        ReportFromEventStream(button, ButtonEvent.short_release, timestamp.AddSeconds(1));

        // Assert
        Assert.Empty(events);
    }

    [Fact]
    public void WhenAButtonIsRegistered_ThenPressCountIsADiscreteStateAtTheContractPosition()
    {
        // Arrange
        var button = CreateButton();
        ((IInterceptorSubject)button).Context.AddFallbackContext(SubjectContextFactory.Create(new ServiceCollection()));

        // Act
        var property = button.TryGetRegisteredSubject()!.TryGetProperty(nameof(HueButton.PressCount))!;

        // Assert
        var metadata = property.TryGetStateMetadata();
        Assert.NotNull(metadata);
        Assert.True(metadata.IsDiscrete);
        Assert.Equal(151, metadata.Position);
    }

    private static HueButton CreateButton() =>
        TestHelpers.CreateButtonDevice([TestHelpers.CreateButtonResource(null)]).Buttons[0];

    private static void Report(HueButton button, ButtonEvent eventType, DateTimeOffset timestamp)
    {
        var resource = TestHelpers.CreateButtonResource(eventType, timestamp);
        resource.Id = button.ResourceId;
        button.Update(resource);
    }

    private static void ReportFromEventStream(HueButton button, ButtonEvent eventType, DateTimeOffset timestamp)
    {
        var resource = TestHelpers.CreateButtonResource(eventType, timestamp);
        resource.Id = button.ResourceId;
        button.ApplyEventStreamUpdate(_ => resource);
    }
}
