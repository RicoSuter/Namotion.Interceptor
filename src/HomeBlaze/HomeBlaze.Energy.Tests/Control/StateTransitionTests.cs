using HomeBlaze.Energy.Control;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Control;
using HomeBlaze.Energy.Tests.Testing.Graph;
using State = HomeBlaze.Energy.Loads.LoadControlState;

namespace HomeBlaze.Energy.Tests.Control;

/// <summary>Each way from one <see cref="LoadControlState"/> to the next ones.</summary>
public class StateTransitionTests
{
    [Theory]
    [InlineData("switched on", new[] { State.NotControlled, State.TakingOver, State.Steering })]
    [InlineData("plugged in", new[] { State.NotControlled, State.TakingOver, State.Steering })]
    [InlineData("switched off", new[] { State.Steering, State.GivingBack, State.NotControlled })]
    [InlineData("mode Normal", new[] { State.Steering, State.GivingBack, State.NotControlled })]
    [InlineData("unplugged", new[] { State.Steering, State.GivingBack, State.NotControlled })]
    [InlineData("data missing", new[] { State.Steering, State.GivingBack, State.NotControlled })]
    [InlineData("switched off and on", new[] { State.Steering, State.GivingBack, State.Steering })]
    [InlineData("mode Off and switched off", new[] { State.Steering, State.KeptOff })]
    [InlineData("kept off and switched on", new[] { State.KeptOff, State.Steering })]
    [InlineData("kept off and mode Normal", new[] { State.KeptOff, State.GivingBack, State.NotControlled })]
    [InlineData("paused by the owner", new[] { State.Steering, State.LeftToOwner })]
    [InlineData("left to the owner and unplugged", new[] { State.LeftToOwner, State.NotControlled })]
    [InlineData("left to the owner and mode changed", new[] { State.LeftToOwner, State.TakingOver, State.Steering })]
    [InlineData("refuses commands", new[] { State.Steering, State.Refused, State.TakingOver, State.Steering })]
    [InlineData("refused and unplugged", new[] { State.Refused, State.NotControlled })]
    [InlineData("refused and mode Normal", new[] { State.Refused, State.NotControlled })]
    [InlineData("refused and switched off", new[] { State.Refused, State.NotControlled })]
    public async Task WhenSomethingHappens_ThenTheStateFollows(string change, State[] expected)
    {
        // Arrange
        await using var house = new ControlledHouse();
        await PrepareAsync(house, change);
        var states = new List<State>();
        house.Stepped = () =>
        {
            if (house.Load.Control is { } state && (states.Count == 0 || states[^1] != state))
            {
                states.Add(state);
            }
        };
        await house.StepAsync();

        // Act
        await ChangeAsync(house, change);
        await house.RunAsync(change == "refuses commands" ? 72 : 20);

        // Assert: the first call runs in the background, so it can have taken over before the step ends.
        Assert.Equal(states.Contains(State.TakingOver) ? expected : expected.Where(state => state != State.TakingOver), states);
    }

    [Fact]
    public async Task WhenTheFirstCallHasNotSavedAnythingYet_ThenTheDeviceIsTakenOver()
    {
        // Arrange
        await using var house = new ControlledHouse { Production = 5000m };

        // Act
        await house.RunUntilAsync(() => house.Data.GetDeviceFiles().Any());

        // Assert
        Assert.Equal(State.TakingOver, house.Load.Control);
        await house.StepAsync();
        Assert.Equal(State.Steering, house.Load.Control);
    }

    private static async Task PrepareAsync(ControlledHouse house, string change)
    {
        house.Production = 5000m;
        switch (change)
        {
            case "switched on":
                house.Manager.IsEnabled = false;
                break;
            case "plugged in":
                SetPluggedIn(house, false);
                break;
            case var _ when change.StartsWith("kept off", StringComparison.Ordinal):
                await house.RunAsync(5);
                house.Load.Mode = FlexibleLoadMode.Off;
                await house.RunAsync(2);
                house.Manager.IsEnabled = false;
                break;
            case var _ when change.StartsWith("left to the owner", StringComparison.Ordinal):
                await house.RunAsync(5);
                house.Charger.Situation = house.Charger.Situation with { IsPaused = true };
                break;
            case var _ when change.StartsWith("refused", StringComparison.Ordinal):
                house.Charger.Respond = command => command == "16 A" ? CommandResult.Accepted : CommandResult.Failed;
                break;
        }

        await house.RunAsync(15);
    }

    private static async Task ChangeAsync(ControlledHouse house, string change)
    {
        switch (change)
        {
            case "switched on" or "kept off and switched on":
                house.Manager.IsEnabled = true;
                break;
            case "plugged in":
                SetPluggedIn(house, true);
                break;
            case "switched off" or "refused and switched off":
                house.Manager.IsEnabled = false;
                break;
            case "mode Normal" or "kept off and mode Normal" or "refused and mode Normal":
                house.Load.Mode = FlexibleLoadMode.Normal;
                break;
            case "unplugged" or "left to the owner and unplugged" or "refused and unplugged":
                SetPluggedIn(house, false);
                break;
            case "data missing":
                house.IsGridReachable = false;
                break;
            case "switched off and on":
                house.Manager.IsEnabled = false;
                await house.StepAsync();
                house.Manager.IsEnabled = true;
                break;
            case "mode Off and switched off":
                house.Load.Mode = FlexibleLoadMode.Off;
                await house.RunAsync(2);
                house.Manager.IsEnabled = false;
                break;
            case "paused by the owner":
                house.Charger.Situation = house.Charger.Situation with { IsPaused = true };
                break;
            case "left to the owner and mode changed":
                house.Load.Mode = FlexibleLoadMode.Fast;
                break;
            case "refuses commands":
                house.Production = 8000m;
                house.Charger.Respond = command =>
                    command == "16 A" || house.Events.Exists(entry => entry.Kind == ControlEventKind.CommandsRefused) ? CommandResult.Accepted : CommandResult.Failed;
                break;
        }
    }

    private static void SetPluggedIn(ControlledHouse house, bool isPluggedIn) =>
        house.Charger.Situation = house.Charger.Situation with { IsPluggedIn = isPluggedIn, IsPaused = false };
}
