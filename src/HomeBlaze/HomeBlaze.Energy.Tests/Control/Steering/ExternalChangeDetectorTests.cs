using HomeBlaze.Energy.Control.Steering;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Tests.Control.Steering;

public class ExternalChangeDetectorTests
{
    private readonly ExternalChangeDetector _detector = new();
    private DateTimeOffset _readAt = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void WhenTheOwnerSwitchesOff_ThenItCountsWithTheSecondReading()
    {
        // Act & Assert
        Assert.Equal((false, false), Follow(isSwitchedOff: false));
        Assert.Equal((false, true), Follow(isSwitchedOff: true));
        Assert.Equal((false, true), Follow(isSwitchedOff: true, isNewReading: false));
        Assert.Equal((true, false), Follow(isSwitchedOff: true));
    }

    [Fact]
    public void WhenOnlyOneReadingShowsIt_ThenItDoesNotCount()
    {
        // Act & Assert
        Assert.Equal((false, true), Follow(isSwitchedOff: true));
        Assert.Equal((false, false), Follow(isSwitchedOff: false));
        Assert.Equal((false, true), Follow(isSwitchedOff: true));
    }

    [Fact]
    public void WhenTheTimeOfTheReadingIsNotKnown_ThenItStaysUncertain()
    {
        // Act
        _detector.Follow(ExternalChange.RespectUntilNotReady, FlexibleLoadMode.Optimize, isReady: true, isSwitchedOff: true, readAt: null);

        // Assert
        Assert.True(_detector.IsUncertain);
    }

    [Theory]
    [InlineData(ExternalChange.RespectUntilNotReady, false)]
    [InlineData(ExternalChange.RespectUntilModeChanged, true)]
    public void WhenTheLoadIsNotReady_ThenTheSettingDecidesWhetherItIsOver(ExternalChange setting, bool isStillLeftToOwner)
    {
        // Arrange
        Follow(isSwitchedOff: true, setting: setting);
        Follow(isSwitchedOff: true, setting: setting);

        // Act: the owner switches it on again himself, which changes nothing.
        Assert.Equal((true, false), Follow(isSwitchedOff: false, setting: setting));
        Follow(isSwitchedOff: false, setting: setting, isReady: false);

        // Assert
        Assert.Equal((isStillLeftToOwner, false), Follow(isSwitchedOff: false, setting: setting));
    }

    [Theory]
    [InlineData(ExternalChange.RespectUntilNotReady)]
    [InlineData(ExternalChange.RespectUntilModeChanged)]
    public void WhenTheModeChanges_ThenItIsOverUntilTheOwnerSwitchesOffAgain(ExternalChange setting)
    {
        // Arrange
        Follow(isSwitchedOff: true, setting: setting);
        Follow(isSwitchedOff: true, setting: setting);
        Follow(isSwitchedOff: true, setting: setting, mode: FlexibleLoadMode.Normal);

        // Act & Assert
        Assert.Equal((false, false), Follow(isSwitchedOff: true, setting: setting));
        Assert.Equal((false, false), Follow(isSwitchedOff: true, setting: setting));
        Follow(isSwitchedOff: false, setting: setting);
        Follow(isSwitchedOff: true, setting: setting);
        Assert.Equal((true, false), Follow(isSwitchedOff: true, setting: setting));
    }

    [Theory]
    [InlineData(ExternalChange.Override, FlexibleLoadMode.Optimize)]
    [InlineData(ExternalChange.RespectUntilNotReady, FlexibleLoadMode.Off)]
    [InlineData(ExternalChange.RespectUntilNotReady, FlexibleLoadMode.Normal)]
    public void WhenItDoesNotMatter_ThenTheLoadIsNotLeftToItsOwner(ExternalChange setting, FlexibleLoadMode mode)
    {
        // Act
        Follow(isSwitchedOff: true, setting: setting, mode: mode);

        // Assert
        Assert.Equal((false, false), Follow(isSwitchedOff: true, setting: setting, mode: mode));
    }

    private (bool IsLeftToOwner, bool IsUncertain) Follow(
        bool isSwitchedOff,
        ExternalChange setting = ExternalChange.RespectUntilNotReady,
        FlexibleLoadMode mode = FlexibleLoadMode.Optimize,
        bool isReady = true,
        bool isNewReading = true)
    {
        _readAt += isNewReading ? TimeSpan.FromSeconds(90) : TimeSpan.Zero;
        _detector.Follow(setting, mode, isReady, isSwitchedOff, _readAt);
        return (_detector.IsLeftToOwner, _detector.IsUncertain);
    }
}
