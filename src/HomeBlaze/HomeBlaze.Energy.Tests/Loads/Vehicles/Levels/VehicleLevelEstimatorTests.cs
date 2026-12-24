using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Loads.Vehicles.Levels;

namespace HomeBlaze.Energy.Tests.Loads.Vehicles.Levels;

public class VehicleLevelEstimatorTests
{
    private const decimal Capacity = 60_000m;

    private static readonly DateTimeOffset PluggedInAt = new(2026, 11, 22, 18, 0, 0, TimeSpan.Zero);

    /// <summary>A car that was unplugged in the morning, plugged in at 18:00 and charges with 10 kW since.</summary>
    private static VehicleEstimateInput Charging(DateTimeOffset now, VehicleReading? reading, VehicleLevelState? state = null) => new()
    {
        Now = now,
        Reading = reading,
        PluggedInAt = PluggedInAt,
        UnpluggedAt = PluggedInAt.AddHours(-10),
        ReportingDelay = TimeSpan.FromMinutes(2),
        GetChargedEnergySince = since => GetEnergy(since, now, 10_000m),
        Capacity = Capacity,
        ChargeLimit = null,
        MinimumLevel = 0.3m,
        WhenUnknown = WhenUnknown.SurplusOnly,
        State = state ?? new VehicleLevelState()
    };

    private static VehicleEstimateInput Idle(DateTimeOffset now, VehicleReading? reading, VehicleLevelState? state = null) =>
        Charging(now, reading, state) with { GetChargedEnergySince = _ => 0m };

    private static decimal GetEnergy(DateTimeOffset since, DateTimeOffset now, decimal power)
    {
        Assert.True(since <= now, "The energy since a time in the future was requested.");
        var start = since > PluggedInAt ? since : PluggedInAt;
        return now > start ? power * (decimal)(now - start).TotalHours : 0m;
    }

    [Fact]
    public void WhenNothingWasChargedSinceTheReading_ThenTheLevelIsTheMeasuredOne()
    {
        // Arrange
        var reading = new VehicleReading(0.4m, PluggedInAt.AddMinutes(-5));

        // Act
        var estimate = VehicleLevelEstimator.Estimate(Idle(PluggedInAt.AddHours(2), reading));

        // Assert
        Assert.Equal(0.4m, estimate.Level);
        Assert.Null(estimate.UnknownReason);
        Assert.Equal(0m, estimate.ChargedEnergy);
        Assert.Equal(reading, estimate.Reading);
    }

    [Fact]
    public void WhenAReadingFromBeforeThePlugInArrivesDuringCharging_ThenAllChargedEnergyIsAdded()
    {
        // Arrange
        var withoutReading = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddHours(1), null));
        var lateReading = new VehicleReading(0.25m, PluggedInAt.AddMinutes(-10));

        // Act
        var estimate = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddHours(2), lateReading, withoutReading.State));

        // Assert
        Assert.Equal(VehicleLevelUnknownReason.NoReading, withoutReading.UnknownReason);
        Assert.Equal(0.55m, estimate.Level); // 0.25 + 20 kWh * 0.9 / 60 kWh
        Assert.True(estimate.ChargedEnergy > 0m);
        Assert.Equal(20_000m, estimate.ChargedEnergy);
    }

    [Fact]
    public void WhenAReadingWasMeasuredDuringCharging_ThenOnlyTheEnergySinceThenIsAdded()
    {
        // Arrange
        var reading = new VehicleReading(0.4m, PluggedInAt.AddHours(1));

        // Act
        var estimate = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddHours(2), reading));

        // Assert
        Assert.Equal(0.55m, estimate.Level);
        Assert.Equal(10_000m, estimate.ChargedEnergy);
    }

    [Fact]
    public void WhenTheSameLevelIsMeasuredAgain_ThenOnlyTheEnergySinceTheNewTimeIsAdded()
    {
        // Arrange
        var first = VehicleLevelEstimator.Estimate(Idle(PluggedInAt, new VehicleReading(0.4m, PluggedInAt.AddHours(-9))));

        // Act
        var estimate = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddHours(2), new VehicleReading(0.4m, PluggedInAt.AddHours(1)), first.State));

        // Assert
        Assert.Equal(0.55m, estimate.Level);
    }

    [Fact]
    public void WhenTheCarReportsNoLevelForAWhile_ThenTheLastReadingStillCounts()
    {
        // Arrange
        var first = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddHours(1), new VehicleReading(0.4m, PluggedInAt)));

        // Act
        var estimate = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddHours(2), null, first.State));

        // Assert
        Assert.Equal(0.7m, estimate.Level);
        Assert.Equal(PluggedInAt, estimate.Reading?.MeasuredAt);
    }

    [Fact]
    public void WhenTheEfficiencyIsSet_ThenItAppliesToTheChargedEnergy()
    {
        // Arrange
        var input = Charging(PluggedInAt.AddHours(3), new VehicleReading(0.2m, PluggedInAt)) with { Efficiency = 0.8m };

        // Act
        var estimate = VehicleLevelEstimator.Estimate(input);

        // Assert
        Assert.Equal(0.6m, estimate.Level);
    }

    [Theory]
    [InlineData(0.7, 0.8, 0.8)] // up to the charge limit
    [InlineData(0.7, null, 1.0)] // up to full without a known limit
    [InlineData(0.85, 0.8, 0.85)] // a limit that was lowered below the measured level takes nothing away
    public void WhenMoreWasChargedThanTheCarTakes_ThenTheLevelEndsAtTheChargeLimit(double measured, double? chargeLimit, double expected)
    {
        // Arrange
        var input = Charging(PluggedInAt.AddHours(5), new VehicleReading((decimal)measured, PluggedInAt)) with { ChargeLimit = (decimal?)chargeLimit };

        // Act
        var estimate = VehicleLevelEstimator.Estimate(input);

        // Assert
        Assert.Equal((decimal)expected, estimate.Level);
    }

    [Fact]
    public void WhenTheMeasuredTimeIsInTheFuture_ThenItCountsFromWhenItWasFirstSeen()
    {
        // Arrange
        var reading = new VehicleReading(0.4m, PluggedInAt.AddHours(1));

        // Act
        var first = VehicleLevelEstimator.Estimate(Charging(PluggedInAt, reading));
        var beforeMeasuredTime = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddMinutes(30), reading, first.State));
        var afterMeasuredTime = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddHours(2), reading, beforeMeasuredTime.State));

        // Assert
        Assert.Equal(0.4m, first.Level);
        Assert.Equal(PluggedInAt, first.Reading?.MeasuredAt);
        Assert.Equal(0.475m, beforeMeasuredTime.Level);
        Assert.Equal(0.7m, afterMeasuredTime.Level);
    }

    [Fact]
    public void WhenTheCarWasUnpluggedAfterTheReading_ThenTheLevelIsUnknownUntilANewReading()
    {
        // Arrange
        var unpluggedAt = PluggedInAt.AddHours(-10);
        var oldReading = new VehicleReading(0.8m, unpluggedAt.AddHours(-1));

        // Act
        var withOldReading = VehicleLevelEstimator.Estimate(Idle(PluggedInAt.AddMinutes(10), oldReading));
        var withNewReading = VehicleLevelEstimator.Estimate(Idle(PluggedInAt.AddMinutes(20), new VehicleReading(0.5m, PluggedInAt.AddMinutes(-5)), withOldReading.State));

        // Assert
        Assert.Null(withOldReading.Level);
        Assert.Equal(VehicleLevelUnknownReason.UnpluggedSinceReading, withOldReading.UnknownReason);
        Assert.Equal(oldReading, withOldReading.Reading);
        Assert.Equal(0.5m, withNewReading.Level);
    }

    [Fact]
    public void WhenTheCarIsUnpluggedAndPluggedInAgain_ThenTheLevelIsUnknown()
    {
        // Arrange
        var reading = new VehicleReading(0.2m, PluggedInAt.AddHours(-1));
        var before = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddMinutes(10), reading));
        var input = Idle(PluggedInAt.AddHours(5), reading, before.State) with { UnpluggedAt = PluggedInAt.AddHours(1), PluggedInAt = PluggedInAt.AddHours(4) };

        // Act
        var estimate = VehicleLevelEstimator.Estimate(input);

        // Assert
        Assert.NotNull(before.Level);
        Assert.Equal(VehicleLevelUnknownReason.UnpluggedSinceReading, estimate.UnknownReason);
        Assert.False(estimate.RequestsFastPower);
    }

    [Fact]
    public void WhenNoUnpluggingIsKnown_ThenAnOldReadingCounts()
    {
        // Arrange
        var input = Idle(PluggedInAt, new VehicleReading(0.4m, PluggedInAt.AddDays(-3))) with { UnpluggedAt = null };

        // Act
        var estimate = VehicleLevelEstimator.Estimate(input);

        // Assert
        Assert.Equal(0.4m, estimate.Level);
    }

    [Theory]
    [InlineData(6.5, true)] // 65 kWh, 58.5 kWh in the battery
    [InlineData(7, false)] // 70 kWh, 63 kWh in the battery
    public void WhenMoreWasChargedThanFitsIntoTheBattery_ThenTheLevelIsUnknown(double hours, bool isKnown)
    {
        // Arrange
        var input = Charging(PluggedInAt.AddHours(hours), new VehicleReading(0.02m, PluggedInAt));

        // Act
        var estimate = VehicleLevelEstimator.Estimate(input);

        // Assert
        Assert.Equal(isKnown ? null : VehicleLevelUnknownReason.TooMuchEnergy, estimate.UnknownReason);
        Assert.Equal(isKnown, estimate.Level is not null);
    }

    [Theory]
    [InlineData(0.325, true)] // 0.15 below the 0.475 that the energy explains
    [InlineData(0.32, false)]
    public void WhenAReadingDuringChargingIsFarBelowTheEstimate_ThenAnotherCarIsPluggedIn(double measured, bool isSameCar)
    {
        // Arrange
        var first = VehicleLevelEstimator.Estimate(Charging(PluggedInAt, new VehicleReading(0.4m, PluggedInAt)));

        // Act
        var now = PluggedInAt.AddMinutes(30);
        var estimate = VehicleLevelEstimator.Estimate(Charging(now, new VehicleReading((decimal)measured, now), first.State));

        // Assert
        Assert.Equal(isSameCar ? null : VehicleLevelUnknownReason.OtherCar, estimate.UnknownReason);
        Assert.Equal(isSameCar ? (decimal)measured : null, estimate.Level);
    }

    [Fact]
    public void WhenAnotherCarIsPluggedIn_ThenTheLevelStaysUnknownUntilItIsUnplugged()
    {
        // Arrange
        var first = VehicleLevelEstimator.Estimate(Charging(PluggedInAt, new VehicleReading(0.6m, PluggedInAt)));
        var other = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddHours(1), new VehicleReading(0.5m, PluggedInAt.AddHours(1)), first.State));
        var later = PluggedInAt.AddHours(2);
        var nextPlugIn = PluggedInAt.AddHours(4);

        // Act
        var withNextReading = VehicleLevelEstimator.Estimate(Charging(later, new VehicleReading(0.5m, later), other.State));
        var afterNextPlugIn = VehicleLevelEstimator.Estimate(
            Idle(nextPlugIn, new VehicleReading(0.45m, nextPlugIn.AddMinutes(-1)), withNextReading.State) with { PluggedInAt = nextPlugIn, UnpluggedAt = later });

        // Assert
        Assert.Equal(VehicleLevelUnknownReason.OtherCar, other.UnknownReason);
        Assert.Equal(VehicleLevelUnknownReason.OtherCar, withNextReading.UnknownReason);
        Assert.Equal(0.45m, afterNextPlugIn.Level);
    }

    [Fact]
    public void WhenALateReadingFitsTheEnergyAtItsTime_ThenItIsTheSameCar()
    {
        // Arrange
        var first = VehicleLevelEstimator.Estimate(Charging(PluggedInAt, new VehicleReading(0.2m, PluggedInAt)));
        var lateReading = new VehicleReading(0.27m, PluggedInAt.AddMinutes(30));

        // Act
        var estimate = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddHours(2), lateReading, first.State));

        // Assert
        Assert.Equal(0.495m, estimate.Level); // The estimate without the reading was 0.5, far above the 0.27 that arrive now.
    }

    [Fact]
    public void WhenTheCarWasDrivenBetweenAReadingAndThePlugIn_ThenALowerReadingIsTheSameCar()
    {
        // Arrange
        var first = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddMinutes(10), new VehicleReading(0.6m, PluggedInAt.AddHours(-9))));
        var now = PluggedInAt.AddMinutes(30);

        // Act
        var estimate = VehicleLevelEstimator.Estimate(Charging(now, new VehicleReading(0.12m, now), first.State));

        // Assert
        Assert.Equal(0.12m, estimate.Level);
        Assert.True(estimate.RequestsFastPower);
    }

    [Fact]
    public void WhenAParkedCarLosesChargeWithoutCharging_ThenItIsTheSameCar()
    {
        // Arrange
        var first = VehicleLevelEstimator.Estimate(Idle(PluggedInAt, new VehicleReading(0.5m, PluggedInAt)));
        var now = PluggedInAt.AddDays(20);

        // Act
        var estimate = VehicleLevelEstimator.Estimate(Idle(now, new VehicleReading(0.28m, now), first.State));

        // Assert
        Assert.Equal(0.28m, estimate.Level);
        Assert.True(estimate.RequestsFastPower);
    }

    [Fact]
    public void WhenTheLevelReachesTheMinimum_ThenFastPowerEndsSlightlyAboveItAndDoesNotFlap()
    {
        // Arrange
        decimal[] levels = [0.29m, 0.3m, 0.304m, 0.305m, 0.3m, 0.299m];
        var state = new VehicleLevelState();
        var requests = new List<bool>();

        // Act
        for (var index = 0; index < levels.Length; index++)
        {
            var now = PluggedInAt.AddMinutes(index);
            var estimate = VehicleLevelEstimator.Estimate(Idle(now, new VehicleReading(levels[index], now), state));
            requests.Add(estimate.RequestsFastPower);
            state = estimate.State;
        }

        // Assert
        Assert.Equal([true, true, true, false, false, true], requests);
    }

    [Theory]
    [InlineData(0.2)] // below the minimum level, which the car never reaches
    [InlineData(0.3)] // at the minimum level, which leaves no room for the hysteresis
    public void WhenTheChargeLimitIsNotAboveTheMinimumLevel_ThenFastPowerEndsAtTheLimit(double chargeLimit)
    {
        // Arrange
        var reading = new VehicleReading(0.19m, PluggedInAt);
        var first = VehicleLevelEstimator.Estimate(Charging(PluggedInAt, reading) with { ChargeLimit = (decimal)chargeLimit });

        // Act
        var full = VehicleLevelEstimator.Estimate(Charging(PluggedInAt.AddHours(2), reading, first.State) with { ChargeLimit = (decimal)chargeLimit });

        // Assert
        Assert.True(first.RequestsFastPower);
        Assert.Equal((decimal)chargeLimit, full.Level);
        Assert.False(full.RequestsFastPower);
    }

    [Theory]
    [InlineData(WhenUnknown.SurplusOnly, false)]
    [InlineData(WhenUnknown.Fast, true)]
    public void WhenTheLevelIsUnknown_ThenTheOwnerDecidesAboutFastPower(WhenUnknown whenUnknown, bool requestsFastPower)
    {
        // Arrange
        var input = Idle(PluggedInAt.AddHours(1), null) with { WhenUnknown = whenUnknown };

        // Act
        var estimate = VehicleLevelEstimator.Estimate(input);

        // Assert
        Assert.Null(estimate.Level);
        Assert.Equal(VehicleLevelUnknownReason.NoReading, estimate.UnknownReason);
        Assert.Equal(requestsFastPower, estimate.RequestsFastPower);
    }

    [Fact]
    public void WhenNoCarIsPluggedIn_ThenNoFastPowerIsRequested()
    {
        // Arrange
        var now = PluggedInAt;
        var withLowLevel = Idle(now, new VehicleReading(0.1m, now)) with { PluggedInAt = null };
        var withUnknownLevel = Idle(now, null) with { PluggedInAt = null, WhenUnknown = WhenUnknown.Fast };

        // Act
        var low = VehicleLevelEstimator.Estimate(withLowLevel);
        var unknown = VehicleLevelEstimator.Estimate(withUnknownLevel);

        // Assert
        Assert.Equal(0.1m, low.Level);
        Assert.False(low.RequestsFastPower);
        Assert.False(unknown.RequestsFastPower);
    }

    [Fact]
    public void WhenAValueIsNotPossible_ThenItThrows()
    {
        // Arrange
        var input = Idle(PluggedInAt, null);

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => new VehicleReading(1.01m, PluggedInAt));
        Assert.Throws<ArgumentOutOfRangeException>(() => new VehicleReading(-0.01m, PluggedInAt));
        Assert.Throws<ArgumentOutOfRangeException>(() => input with { Capacity = 0m });
        Assert.Throws<ArgumentOutOfRangeException>(() => input with { Efficiency = 0m });
        Assert.Throws<ArgumentOutOfRangeException>(() => input with { Efficiency = 1.01m });
        Assert.Throws<ArgumentOutOfRangeException>(() => input with { ReportingDelay = TimeSpan.FromSeconds(-1) });
        Assert.Throws<ArgumentOutOfRangeException>(() => input with { ReportingDelay = TimeSpan.FromMinutes(61) });
        Assert.Throws<ArgumentOutOfRangeException>(() => input with { ChargeLimit = -0.01m });
        Assert.Throws<ArgumentOutOfRangeException>(() => input with { ChargeLimit = 1.01m });
        Assert.Throws<ArgumentOutOfRangeException>(() => input with { MinimumLevel = -0.01m });
        Assert.Throws<ArgumentOutOfRangeException>(() => input with { MinimumLevel = 1.01m });
    }
}
