using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Allocation.Circuits;

/// <summary>
/// How a load at fixed power that draws practically nothing leaves its room in a circuit whose limit the devices keep.
/// </summary>
public class AllocatorCircuitDrawTests
{
    private static readonly TimeSpan StopDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StartDelay = TimeSpan.FromMinutes(5);

    [Theory]
    [InlineData(FlexibleLoadMode.Normal, false, LoadReasonKind.Normal)]
    [InlineData(FlexibleLoadMode.Fast, false, LoadReasonKind.Fast)]
    [InlineData(FlexibleLoadMode.Optimize, true, LoadReasonKind.BelowMinimumLevel)]
    public void WhenTheDevicesKeepTheLimit_ThenTheNextLoadGetsTheRoomOfAFullCar(
        FlexibleLoadMode mode, bool requestsFastPower, LoadReasonKind expectedReason)
    {
        // Arrange
        var scenario = CreateScenario(mode, draw: 200m);
        scenario.Change(load => load with { RequestsFastPower = requestsFastPower, FillLevel = 0.2m }, "A");
        scenario.Run(20000m);

        // Act
        scenario.RunFor(StopDelay - AllocationScenario.ControlInterval, 20000m);
        var beforeDelay = scenario.Decisions;
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);
        var detected = scenario.Decisions;
        var detectedAt = scenario.Now;
        scenario.RunFor(StartDelay, 20000m);

        // Assert
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), beforeDelay[1].Reason);
        Assert.Equal(new LoadReason(LoadReasonKind.StartingSoon, detectedAt + StartDelay), detected[1].Reason);
        Assert.Equal(LoadSetpoint.OfPower(10350m), scenario["B"].Setpoint);
        Assert.Equal(beforeDelay[0].Setpoint, scenario["A"].Setpoint);
        Assert.Equal(mode == FlexibleLoadMode.Normal ? LoadSetpoint.Normal : LoadSetpoint.OfPower(11040m), scenario["A"].Setpoint);
        Assert.Equal(new LoadReason(expectedReason), scenario["A"].Reason);
    }

    [Fact]
    public void WhenTheDevicesDoNotKeepTheLimit_ThenTheNextLoadKeepsWaiting()
    {
        // Arrange
        var scenario = CreateScenario(FlexibleLoadMode.Normal, draw: 200m, isEnforced: false);

        // Act
        scenario.Run(20000m);
        scenario.RunFor(TimeSpan.FromHours(1), 20000m);

        // Assert
        AssertWaits(scenario);
    }

    [Theory]
    [InlineData(690, 0)]
    [InlineData(689, 10350)]
    public void WhenTheFullCarDrawsAgain_ThenTheOtherYieldsInTheNextCycle(int draw, int expectedPower)
    {
        // Arrange
        var scenario = CreateScenario(FlexibleLoadMode.Normal, draw: 200m);
        LeaveRoom(scenario);
        scenario.RunFor(TimeSpan.FromMinutes(2), 20000m);
        SetDraw(scenario, draw);

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);

        // Assert
        Assert.Equal(expectedPower, scenario["B"].Setpoint.Power);
    }

    [Fact]
    public void WhenALoadAtFixedPowerDrawsAPartOfIt_ThenTheOtherStillYields()
    {
        // Arrange
        var scenario = CreateScenario(FlexibleLoadMode.Fast, draw: 5520m);

        // Act
        scenario.Run(20000m);
        scenario.RunFor(TimeSpan.FromHours(1), 20000m);

        // Assert
        AssertWaits(scenario);
    }

    [Fact]
    public void WhenAReadingIsMissing_ThenNothingChanges()
    {
        // Arrange
        var scenario = CreateScenario(FlexibleLoadMode.Normal, draw: 200m);
        LeaveRoom(scenario);
        SetDraw(scenario, null);

        // Act
        scenario.RunFor(TimeSpan.FromHours(1), 20000m);

        // Assert
        Assert.Equal(LoadSetpoint.OfPower(10350m), scenario["B"].Setpoint);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Off, true)]
    [InlineData(FlexibleLoadMode.Normal, false)]
    public void WhenTheFullCarWasOffOrNotReady_ThenItCountsWithItsMaximumAgain(FlexibleLoadMode mode, bool isReady)
    {
        // Arrange
        var scenario = CreateScenario(FlexibleLoadMode.Normal, draw: 200m);
        LeaveRoom(scenario);
        scenario.Change(load => load with { Mode = mode, IsReady = isReady }, "A");
        scenario.RunFor(TimeSpan.FromMinutes(10), 20000m);
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Normal, IsReady = true }, "A");

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);

        // Assert
        AssertWaits(scenario);
        Assert.Null(scenario["A"].State.DrawsLessSince);
    }

    [Fact]
    public void WhenALoadThatDrawsAPartChangesFromOptimizeToFast_ThenItCountsWithItsMaximum()
    {
        // Arrange
        var scenario = CreateScenario(FlexibleLoadMode.Optimize, draw: 7000m);
        scenario.Run(20000m);
        scenario.RunFor(StopDelay, 20000m);
        var optimized = scenario["A"].State;
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Fast, Power = null }, "A");

        // Act
        scenario.RunFor(TimeSpan.FromMinutes(30), 20000m);

        // Assert
        Assert.Equal(7000m, optimized.MeasuredDraw);
        Assert.Null(scenario["A"].State.MeasuredDraw);
        AssertWaits(scenario);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(null)]
    public void WhenAFullCarChangesFromOptimizeToFast_ThenTheOtherKeepsRunning(int? reading)
    {
        // Arrange
        var scenario = CreateScenario(FlexibleLoadMode.Optimize, draw: 200m);
        LeaveRoom(scenario);
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Fast, Power = reading }, "A");

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(11040m), LoadSetpoint.OfPower(10350m)], scenario.Decisions.Select(decision => decision.Setpoint));
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Normal)]
    [InlineData(FlexibleLoadMode.Fast)]
    public void WhenAFullCarChangesToOptimize_ThenItStaysFullAndTheOtherKeepsRunning(FlexibleLoadMode mode)
    {
        // Arrange
        var scenario = CreateScenario(mode, draw: 200m);
        LeaveRoom(scenario);
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Optimize }, "A");

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(4140m), LoadSetpoint.OfPower(10350m)], scenario.Decisions.Select(decision => decision.Setpoint));
        Assert.Equal(new LoadReason(LoadReasonKind.DrawsLess), scenario["A"].Reason);
    }

    [Theory]
    [InlineData(FlexibleLoadMode.Normal)]
    [InlineData(FlexibleLoadMode.Fast)]
    public void WhenAFullCarDrawsAgainWhileItChangesToOptimize_ThenItCountsWithWhatItDraws(FlexibleLoadMode mode)
    {
        // Arrange
        var scenario = CreateScenario(mode, draw: 200m);
        LeaveRoom(scenario);
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Optimize, Power = 11000m }, "A");

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);

        // Assert
        Assert.Null(scenario["A"].State.MeasuredDraw);
        Assert.All(scenario.Decisions, decision => Assert.Equal(LoadSetpoint.OfPower(5520m), decision.Setpoint));
    }

    [Theory]
    [InlineData(true, 10350)]
    [InlineData(false, 0)]
    public void WhenAFullCarStartsAgainAfterItsCircuitWasFull_ThenTheOtherGetsTheRoomOnlyWhereTheDevicesKeepTheLimit(
        bool isEnforced, int expectedOther)
    {
        // Arrange
        var scenario = CreateScenario(FlexibleLoadMode.Optimize, draw: 200m, isEnforced);
        scenario.Run(20000m);
        scenario.RunFor(StopDelay, 20000m);
        SetUnmanagedPower(scenario, 11040m);
        scenario.RunFor(TimeSpan.FromMinutes(20), 20000m);
        var stopped = scenario["A"];
        SetDraw(scenario, 0m);

        // Act
        SetUnmanagedPower(scenario, isEnforced ? 0m : 4140m);
        scenario.RunFor(StartDelay + AllocationScenario.ControlInterval, 20000m);

        // Assert
        Assert.Equal((LoadSetpoint.Off, 200m), (stopped.Setpoint, stopped.State.MeasuredDraw));
        Assert.Equal([4140m, expectedOther], scenario.Decisions.Select(decision => decision.Setpoint.Power));
        Assert.Equal(200m, scenario["A"].State.MeasuredDraw);
    }

    [Fact]
    public void WhenAFullCarIsKeptAtItsMinimum_ThenItStaysFullWhileItsCircuitIsFull()
    {
        // Arrange
        var scenario = CreateScenario(FlexibleLoadMode.Optimize, draw: 200m);
        scenario.Change(load => load with { Options = new LoadOptions { ChangeThreshold = 690m, WhenNoSurplus = WhenNoSurplus.Minimum } }, "A");
        scenario.Run(0m);
        scenario.RunFor(StopDelay, 0m);
        SetUnmanagedPower(scenario, 11040m);
        scenario.RunFor(TimeSpan.FromMinutes(10), 0m);
        var stopped = scenario["A"];
        SetUnmanagedPower(scenario, 0m);

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 0m);

        // Assert
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), stopped.Reason);
        Assert.Equal(LoadSetpoint.OfPower(4140m), scenario["A"].Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.DrawsLess), scenario["A"].Reason);
    }

    [Fact]
    public void WhenAWaitingFullCarChangesToFast_ThenItLeavesItsRoomToTheOtherFromTheFirstCycle()
    {
        // Arrange
        var scenario = CreateScenario(FlexibleLoadMode.Optimize, draw: 200m);
        LeaveRoom(scenario);
        scenario.RunFor(TimeSpan.FromMinutes(20), 0m);
        scenario.RunFor(StartDelay, 20000m);
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Fast, Power = 0m }, "A");

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);

        // Assert
        Assert.Equal([LoadSetpoint.OfPower(11040m), LoadSetpoint.OfPower(10350m)], scenario.Decisions.Select(decision => decision.Setpoint));
    }

    [Fact]
    public void WhenAFullCarChangesItsModeDuringTheDelay_ThenTheDelayGoesOn()
    {
        // Arrange
        var scenario = CreateScenario(FlexibleLoadMode.Optimize, draw: 200m);
        scenario.Run(20000m);
        scenario.RunFor(StopDelay - AllocationScenario.ControlInterval, 20000m);
        scenario.Change(load => load with { Mode = FlexibleLoadMode.Fast }, "A");

        // Act
        scenario.RunFor(AllocationScenario.ControlInterval, 20000m);

        // Assert
        Assert.Equal(200m, scenario["A"].State.MeasuredDraw);
    }

    /// <summary>Load A runs at 11040 W for an hour, and B waits in the same circuit, which has room for one of them.</summary>
    private static AllocationScenario CreateScenario(FlexibleLoadMode mode, decimal? draw, bool isEnforced = true) => new(
        AllocationScenario.CreateRunningLoad("A", 11040m, TimeSpan.FromMinutes(10)) with { Mode = mode, Power = draw, Circuit = "Wallboxes" },
        AllocationScenario.CreateLoad("B") with { Circuit = "Wallboxes" })
    {
        Circuits = [new CircuitInput("Wallboxes", Parent: null, MaximumPower: null, MaximumCurrent: 16m, isEnforced, UnmanagedPower: 0m)]
    };

    /// <summary>Runs until the full load A has left its room to B.</summary>
    private static void LeaveRoom(AllocationScenario scenario)
    {
        scenario.Run(20000m);
        scenario.RunFor(StopDelay + StartDelay, 20000m);
        Assert.Equal(LoadSetpoint.OfPower(10350m), scenario["B"].Setpoint);
    }

    private static void SetDraw(AllocationScenario scenario, decimal? power) => scenario.Change(load => load with { Power = power }, "A");

    private static void SetUnmanagedPower(AllocationScenario scenario, decimal power) =>
        scenario.Circuits = [scenario.Circuits[0] with { UnmanagedPower = power }];

    private static void AssertWaits(AllocationScenario scenario)
    {
        Assert.Equal(LoadSetpoint.Off, scenario["B"].Setpoint);
        Assert.Equal(new LoadReason(LoadReasonKind.LimitedByCircuit), scenario["B"].Reason);
    }
}
