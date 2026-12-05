using HomeBlaze.Abstractions.Inputs;

namespace HomeBlaze.Abstractions.Tests;

public class ButtonAbstractionTests
{
    [Fact]
    public void WhenButtonEventSetsNoPressCount_ThenItIsOne()
    {
        // Act
        var buttonEvent = new ButtonEvent
        {
            Button = null!,
            ButtonState = ButtonState.Release,
            Timestamp = DateTimeOffset.UnixEpoch,
            DeviceId = "button"
        };

        // Assert
        Assert.Equal(1, buttonEvent.PressCount);
    }
}
