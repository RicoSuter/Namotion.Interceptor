using HomeBlaze.Energy.Control.Ownership;
using Microsoft.Extensions.Time.Testing;

namespace HomeBlaze.Energy.Tests.Control.Saving;

public class ManagerRegistryTests
{
    private readonly ManagerRegistry _registry = new();
    private readonly ControlOwner _first = new(() => "First");
    private readonly ControlOwner _second = new(() => "Second");

    [Fact]
    public void WhenAnotherOwnerHasOnePath_ThenNoneIsClaimed()
    {
        // Arrange
        Assert.Null(_registry.TryClaim(_first, ["/Grid", "/Car"]));

        // Act
        var conflict = _registry.TryClaim(_second, ["/Other", "/car"]);

        // Assert
        Assert.Equal(("/car", _first), (conflict!.Path, conflict.Owner));
        Assert.Null(_registry.TryClaim(_first, ["/Other"]));
    }

    [Fact]
    public void WhenPathsAreReleased_ThenOthersCanHaveThem()
    {
        // Arrange
        var stops = 0;
        _registry.OwnerStopped += () => stops++;
        _registry.TryClaim(_first, ["/Grid", "/Car"]);

        // Act
        _registry.ReleaseExcept(_first, new HashSet<string> { "/Car" });

        // Assert
        Assert.Null(_registry.TryClaim(_second, ["/Grid"]));
        Assert.NotNull(_registry.TryClaim(_second, ["/Car"]));
        Assert.Equal(0, stops);
        _registry.Stop(_first);
        Assert.Equal(1, stops);
        Assert.Null(_registry.TryClaim(_second, ["/Car"]));
    }

    [Fact]
    public void WhenADeviceLosesItsOwnerAndItsManager_ThenItsTimeWithoutThemBegins()
    {
        // Arrange
        var time = new FakeTimeProvider();
        _registry.TryClaim(_first, ["/Car"]);
        Assert.Equal(TimeSpan.Zero, _registry.GetAbandonedTime("/Car", isManagerGone: true, time));
        time.Advance(TimeSpan.FromMinutes(10));
        _registry.ReleaseExcept(_first, new HashSet<string>());

        // Act
        var atFirst = _registry.GetAbandonedTime("/Car", isManagerGone: true, time);
        time.Advance(TimeSpan.FromMinutes(2));

        // Assert
        Assert.Equal((TimeSpan.Zero, TimeSpan.FromMinutes(2)), (atFirst, _registry.GetAbandonedTime("/Car", isManagerGone: true, time)));
        Assert.Equal(TimeSpan.Zero, _registry.GetAbandonedTime("/Car", isManagerGone: false, time));
        Assert.Equal(TimeSpan.Zero, _registry.GetAbandonedTime("/Car", isManagerGone: true, time));
        time.Advance(TimeSpan.FromMinutes(2));
        _registry.TryClaim(_second, ["/Car"]);
        Assert.Equal(TimeSpan.Zero, _registry.GetAbandonedTime("/Car", isManagerGone: true, time));
    }
}
