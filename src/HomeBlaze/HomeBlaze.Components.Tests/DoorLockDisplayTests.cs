using HomeBlaze.Abstractions.Devices.Locks;
using HomeBlaze.Abstractions.Sensors;
using HomeBlaze.Components.Controls;
using HomeBlaze.Services;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Display;
using MudBlazor;
using Namotion.Interceptor;
using Xunit;

namespace HomeBlaze.Components.Tests;

public class DoorLockDisplayTests
{
    private static readonly SubjectPathResolver Resolver = new(InterceptorSubjectContext.Create(), () => null);

    private const string ClosedDoor = Icons.Material.Filled.DoorFront;
    private const string OpenDoor = Icons.Material.Filled.MeetingRoom;
    private const string Locked = Icons.Material.Filled.Lock;
    private const string Unlocked = Icons.Material.Filled.LockOpen;
    private const string Moving = Icons.Material.Filled.HourglassTop;
    private const string Jammed = Icons.Material.Filled.LockReset;
    private const string Unknown = Icons.Material.Filled.QuestionMark;

    [Theory]
    [InlineData(DoorLockState.Locked, DoorState.Closed, ClosedDoor, Locked, Color.Default, "Locked", "Locked, unlocks on click", "Unlock")]
    [InlineData(DoorLockState.Locked, DoorState.Open, OpenDoor, Locked, Color.Default, "Locked · open", "Locked · open, unlocks on click", "Unlock")]
    [InlineData(DoorLockState.Unlocked, DoorState.Closed, ClosedDoor, Unlocked, Color.Warning, "Unlocked", "Unlocked, locks on click", "Lock")]
    [InlineData(DoorLockState.Unlocked, DoorState.Open, OpenDoor, Unlocked, Color.Warning, "Unlocked · open", "Unlocked · open, locks on click", "Lock")]
    [InlineData(DoorLockState.Unlocked, null, ClosedDoor, Unlocked, Color.Warning, "Unlocked", "Unlocked, locks on click", "Lock")]
    [InlineData(DoorLockState.Unlatched, DoorState.Closed, ClosedDoor, Unlocked, Color.Warning, "Unlatched", "Unlatched, locks on click", "Lock")]
    [InlineData(DoorLockState.Unlatched, DoorState.Open, OpenDoor, Unlocked, Color.Warning, "Unlatched · open", "Unlatched · open, locks on click", "Lock")]
    [InlineData(DoorLockState.Locking, DoorState.Closed, ClosedDoor, Moving, Color.Default, "Locking…", "Locking…", null)]
    [InlineData(DoorLockState.Locking, DoorState.Open, OpenDoor, Moving, Color.Default, "Locking… · open", "Locking… · open", null)]
    [InlineData(DoorLockState.Unlocking, DoorState.Closed, ClosedDoor, Moving, Color.Default, "Unlocking…", "Unlocking…", null)]
    [InlineData(DoorLockState.Unlocking, DoorState.Open, OpenDoor, Moving, Color.Default, "Unlocking… · open", "Unlocking… · open", null)]
    [InlineData(DoorLockState.Unlatching, DoorState.Closed, ClosedDoor, Moving, Color.Default, "Unlatching…", "Unlatching…", null)]
    [InlineData(DoorLockState.Unlatching, DoorState.Open, OpenDoor, Moving, Color.Default, "Unlatching… · open", "Unlatching… · open", null)]
    [InlineData(DoorLockState.Jammed, DoorState.Closed, ClosedDoor, Jammed, Color.Error, "Jammed", "Jammed, locks on click", "Lock")]
    [InlineData(DoorLockState.Jammed, DoorState.Open, OpenDoor, Jammed, Color.Error, "Jammed · open", "Jammed · open, locks on click", "Lock")]
    [InlineData(null, DoorState.Closed, ClosedDoor, Unknown, Color.Default, "Unknown", "Unknown", null)]
    [InlineData(null, DoorState.Open, OpenDoor, Unknown, Color.Default, "Unknown · open", "Unknown · open", null)]
    public void WhenLockAndDoorAreInAState_ThenTheTileShowsTheirAppearance(
        DoorLockState? lockState, DoorState? doorState,
        string doorIcon, string badgeIcon, Color fill, string subtitle, string description, string? operation)
    {
        // Act
        var appearance = DoorLockDisplay.Get(lockState, doorState, UnrestrictedPermissions.Instance);

        // Assert
        Assert.Equal(new DoorLockAppearance(doorIcon, badgeIcon, fill, ValueColor.Default, subtitle, description, operation), appearance);
    }

    private static ValueMap CreateMap() => new()
    {
        Cases =
        [
            new ValueMapCase { Value = "Locked", Text = "Secured", Color = "Tertiary", Icon = "Key" },
            new ValueMapCase { Value = "unlocked", Text = "Not secured", Color = "Warning" },
            new ValueMapCase { Value = "Locking", Color = "Info", Icon = "Sync" },
            new ValueMapCase { Value = "Unlatched", Text = "Latch pulled" }
        ]
    };

    [Theory]
    [InlineData(DoorLockState.Locked, DoorState.Closed, ClosedDoor, Icons.Material.Filled.Key, Color.Tertiary, "Secured", "Secured, unlocks on click", "Unlock")]
    [InlineData(DoorLockState.Locked, DoorState.Open, OpenDoor, Icons.Material.Filled.Key, Color.Tertiary, "Secured", "Secured, unlocks on click", "Unlock")]
    [InlineData(DoorLockState.Unlocked, DoorState.Open, OpenDoor, Unlocked, Color.Warning, "Not secured", "Not secured, locks on click", "Lock")]
    [InlineData(DoorLockState.Locking, DoorState.Open, OpenDoor, Icons.Material.Filled.Sync, Color.Info, "Locking…", "Locking…", null)]
    [InlineData(DoorLockState.Unlatched, DoorState.Closed, ClosedDoor, Unlocked, Color.Default, "Latch pulled", "Latch pulled, locks on click", "Lock")]
    public void WhenMapHasACaseForTheLockState_ThenTheCaseGivesTheTextFillAndBadgeWithoutTheOpenDoor(
        DoorLockState lockState, DoorState doorState,
        string doorIcon, string badgeIcon, Color fill, string subtitle, string description, string? operation)
    {
        // Arrange
        var map = CreateMap();

        // Act
        var appearance = DoorLockDisplay.Get(lockState, doorState, UnrestrictedPermissions.Instance, map, subject: null, resolver: Resolver);

        // Assert
        Assert.Equal(new DoorLockAppearance(doorIcon, badgeIcon, fill, ValueColor.Default, subtitle, description, operation), appearance);
    }

    [Fact]
    public void WhenCaseForTheLockStateHasATextColor_ThenTheAppearanceHasItWithTheFill()
    {
        // Arrange
        var map = new ValueMap
        {
            Cases = [new ValueMapCase { Value = "Locked", Color = "Info", TextColor = "#ffffff" }]
        };

        // Act
        var appearance = DoorLockDisplay.Get(DoorLockState.Locked, DoorState.Closed, UnrestrictedPermissions.Instance, map, subject: null, resolver: Resolver);

        // Assert
        Assert.Equal(Color.Info, appearance.Fill.Theme);
        Assert.Equal("#ffffff", appearance.TextColor.Css);
    }

    [Theory]
    [InlineData(DoorLockState.Jammed, DoorState.Open)]
    [InlineData(DoorLockState.Unlocking, DoorState.Closed)]
    [InlineData(null, DoorState.Open)]
    public void WhenMapHasNoCaseForTheLockState_ThenTheTileShowsItsOwnAppearance(DoorLockState? lockState, DoorState doorState)
    {
        // Arrange
        var map = CreateMap();

        // Act
        var appearance = DoorLockDisplay.Get(lockState, doorState, UnrestrictedPermissions.Instance, map, subject: null, resolver: Resolver);

        // Assert
        Assert.Equal(DoorLockDisplay.Get(lockState, doorState, UnrestrictedPermissions.Instance), appearance);
    }

    [Fact]
    public void WhenMapHasACaseForEveryStateByItsRawText_ThenEveryStateIsMatched()
    {
        // Arrange
        var states = Enum.GetValues<DoorLockState>();
        var map = new ValueMap
        {
            Cases = [.. states.Select(state => new ValueMapCase { Value = RawValueFormatter.Format(state), Text = "mapped" })]
        };

        foreach (var state in states)
        {
            // Act
            var appearance = DoorLockDisplay.Get(state, DoorState.Closed, UnrestrictedPermissions.Instance, map, subject: null, resolver: Resolver);

            // Assert
            Assert.Equal("mapped", appearance.Subtitle);
        }
    }
}
