using HomeBlaze.Energy.Tests.Testing;

namespace HomeBlaze.Energy.Tests.Simulation.Vehicles;

/// <summary>
/// Cars of one and of three phases at the same charger, which is configured for three.
/// </summary>
public class SessionPhasesTests
{
    [Fact]
    public void WhenTheSunIsOnlyEnoughForOnePhase_ThenOnlyACarThatIsKnownToUseOneCharges()
    {
        // Arrange: 2 kW of sun on three days. Until the first car has charged, nobody knows its phases. Then the last known ones are assumed.
        var house = new ConstructedHouse(72)
            .SetPv(10, 16, 2000).SetPv(34, 40, 2000).SetPv(58, 64, 2000)
            .AddSession(1, 8, 20, 5_000m, 3680m).ChangeSession(session => session with { Phases = 1 })
            .AddSession(1, 32, 44, 5_000m, 3680m).ChangeSession(session => session with { Phases = 1 })
            .AddSession(1, 56, 68, 5_000m, 11040m).ChangeSession(session => session with { Phases = 3 });

        // Act
        var sessions = house.Run().Results.Sessions;

        // Assert
        Assert.Equal(0m, sessions[0].WithManager.Energy.Total);
        Assert.Equal(5_000m, sessions[1].WithManager.Energy.FromPv, 6);
        Assert.True(sessions[2].WithManager.Energy.Total > 0m);
        Assert.True(sessions[2].WithManager.EndedAt - sessions[2].WithManager.StartedAt < TimeSpan.FromMinutes(20));
    }

    [Fact]
    public void WhenTheCarChargesOnOtherPhasesThanAssumed_ThenTheManagerCorrectsItsPowerAfterTheFirstStep()
    {
        // Arrange: 5 kW of sun are 7 A with three phases and 16 A with one.
        var house = new ConstructedHouse(24).SetPv(10, 16, 5000).AddSession(1, 8, 20, 10_000m, 3680m).ChangeSession(session => session with { Phases = 1 });

        // Act
        var results = house.Run().Results;

        // Assert: the first step of 30 s, 5.5 min after the sun, has the 7 A of the setpoint on one phase, then the power follows the sun.
        var power = results.DayProfiles.Single().WithManager.Loads.Single().Power;
        Assert.Equal((1610f + 8 * 3680f) / 10, power[121]);
        Assert.Equal(3680f, power[122]);
        var charging = results.Sessions.Single().WithManager;
        Assert.Equal((10_000m, 0m), (decimal.Round(charging.Energy.FromPv, 6), charging.Energy.FromGrid));
    }

    [Fact]
    public void WhenTheChargerIsConfiguredForOnePhase_ThenACarWithThreeStillChargesWithItsPower()
    {
        // Arrange
        var house = new ConstructedHouse(24).ChangeLoad(1, load => load.WithPhases(1)).AddSession(1, 8, 20, 11_040m);

        // Act
        var configured = house.Run().Results.Sessions.Single().WithoutManager;
        var recorded = house.ChangeSession(session => session with { Phases = 3 }).Run().Results.Sessions.Single().WithoutManager;

        // Assert
        Assert.Equal((house.At(11), house.At(9)), (configured.EndedAt, recorded.EndedAt));
    }
}
