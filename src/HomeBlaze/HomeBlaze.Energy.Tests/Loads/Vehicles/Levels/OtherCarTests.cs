using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Loads.Vehicles.Levels;

namespace HomeBlaze.Energy.Tests.Loads.Vehicles.Levels;

/// <summary>
/// Whether the configured car is the one at the charger: a guest must not be charged by the level of the configured car, and the configured car
/// must not be taken for a guest.
/// </summary>
public class OtherCarTests
{
    private const decimal Capacity = 60_000m;

    private static readonly DateTimeOffset PluggedInAt = new(2026, 11, 22, 18, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan ReportingDelay = TimeSpan.FromMinutes(2);

    private static VehicleLevelEstimate Estimate(DateTimeOffset now, VehicleReading? reading, VehicleLevelState? state, Func<DateTimeOffset, decimal> getEnergyUntil) =>
        VehicleLevelEstimator.Estimate(CreateInput(now, reading, state, getEnergyUntil));

    private static VehicleEstimateInput CreateInput(DateTimeOffset now, VehicleReading? reading, VehicleLevelState? state, Func<DateTimeOffset, decimal> getEnergyUntil) =>
        new()
        {
            Now = now,
            Reading = reading,
            PluggedInAt = PluggedInAt,
            UnpluggedAt = PluggedInAt.AddHours(-10),
            ReportingDelay = ReportingDelay,
            GetChargedEnergySince = since => getEnergyUntil(now) - getEnergyUntil(since),
            Capacity = Capacity,
            ChargeLimit = 0.8m,
            MinimumLevel = 0.3m,
            WhenUnknown = WhenUnknown.SurplusOnly,
            State = state ?? new VehicleLevelState()
        };

    /// <summary>The energy in Wh that a charger delivered until the time, with 10 kW from the plug in to the end.</summary>
    private static Func<DateTimeOffset, decimal> ChargingUntil(TimeSpan end) => time =>
        10_000m * (decimal)Math.Clamp((time - PluggedInAt).TotalMinutes, 0d, end.TotalMinutes) / 60m;

    private static readonly Func<DateTimeOffset, decimal> Charging = ChargingUntil(TimeSpan.FromDays(1));

    private static readonly Func<DateTimeOffset, decimal> NotCharging = _ => 0m;

    /// <summary>Estimates every minute, with a reading of the level at every interval.</summary>
    private static List<VehicleLevelEstimate> Play(
        TimeSpan duration, TimeSpan readingInterval, Func<DateTimeOffset, decimal> getLevel, Func<DateTimeOffset, decimal> getEnergyUntil)
    {
        VehicleReading? reading = null;
        var state = new VehicleLevelState();
        var estimates = new List<VehicleLevelEstimate>();
        for (var elapsed = TimeSpan.Zero; elapsed <= duration; elapsed += TimeSpan.FromMinutes(1))
        {
            var now = PluggedInAt + elapsed;
            if (elapsed.Ticks % readingInterval.Ticks == 0)
            {
                reading = new VehicleReading(getLevel(now), now);
            }

            var estimate = Estimate(now, reading, state, getEnergyUntil);
            state = estimate.State;
            estimates.Add(estimate);
        }

        return estimates;
    }

    /// <summary>Returns the first unknown level of <see cref="Play"/>, or the last one when it is always known.</summary>
    private static VehicleLevelEstimate Run(
        TimeSpan duration, TimeSpan readingInterval, Func<DateTimeOffset, decimal> getLevel, Func<DateTimeOffset, decimal> getEnergyUntil)
    {
        var estimates = Play(duration, readingInterval, getLevel, getEnergyUntil);
        return estimates.Find(estimate => estimate.UnknownReason is not null) ?? estimates[^1];
    }

    private static decimal GetHours(DateTimeOffset time) => (decimal)Math.Max(0d, (time - PluggedInAt).TotalHours);

    private static decimal WholePercent(decimal level) => Math.Floor(level * 100m) / 100m;

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(120)]
    public void WhenAGuestChargesWhileTheConfiguredCarReportsElsewhere_ThenItIsAnotherCar(int readingMinutes)
    {
        // Arrange
        var level = 0.25m;

        // Act
        var estimate = Run(TimeSpan.FromHours(4), TimeSpan.FromMinutes(readingMinutes), _ => level, Charging);

        // Assert
        Assert.Equal(VehicleLevelUnknownReason.OtherCar, estimate.UnknownReason);
        Assert.False(estimate.RequestsFastPower);
    }

    [Fact]
    public void WhenAGuestChargesWhileTheConfiguredCarDoesNotReport_ThenTheLevelIsUnknownFromTheStart()
    {
        // Arrange
        var reading = new VehicleReading(0.2m, PluggedInAt.AddHours(-11));

        // Act
        var atPlugIn = Estimate(PluggedInAt, reading, null, Charging);
        var later = Estimate(PluggedInAt.AddHours(3), reading, atPlugIn.State, Charging);

        // Assert
        Assert.Equal(VehicleLevelUnknownReason.UnpluggedSinceReading, atPlugIn.UnknownReason);
        Assert.Equal(VehicleLevelUnknownReason.UnpluggedSinceReading, later.UnknownReason);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(120)]
    public void WhenTheConfiguredCarChargesSlowerThanExpected_ThenItIsTheSameCar(int readingMinutes)
    {
        // Arrange: 70 % of the delivered energy arrive instead of 90 %
        decimal GetLevel(DateTimeOffset time) => WholePercent(0.2m + Charging(time) * 0.7m / Capacity);

        // Act
        var estimate = Run(TimeSpan.FromHours(4), TimeSpan.FromMinutes(readingMinutes), GetLevel, Charging);

        // Assert
        Assert.Null(estimate.UnknownReason);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.78)]
    public void WhenTheConfiguredCarStaysAtItsChargeLimitAndStillDraws_ThenItIsTheSameCar(double startLevel)
    {
        // Arrange: it stops 1 % below its limit and then uses the energy for its climate
        decimal GetLevel(DateTimeOffset time) => WholePercent(Math.Min(0.79m, (decimal)startLevel + Charging(time) * 0.9m / Capacity));

        // Act
        var estimate = Run(TimeSpan.FromHours(6), TimeSpan.FromMinutes(10), GetLevel, Charging);

        // Assert
        Assert.Null(estimate.UnknownReason);
        Assert.Equal(0.79m, estimate.Reading?.Level);
    }

    [Fact]
    public void WhenTheFirstReadingIsSeenBeforeTheChargerReportsThePlugIn_ThenACarAtItsChargeLimitIsTheSameCar()
    {
        // Arrange: the car draws for its climate at 79 % of a limit of 80 %
        var firstReading = new VehicleReading(0.79m, PluggedInAt.AddMinutes(1));
        var beforeThePlugIn = VehicleLevelEstimator.Estimate(CreateInput(PluggedInAt.AddMinutes(1), firstReading, null, Charging) with { PluggedInAt = null });
        var now = PluggedInAt.AddHours(1).AddMinutes(1);

        // Act: 15 % more are expected from the energy alone
        var estimate = Estimate(now, new VehicleReading(0.79m, now), beforeThePlugIn.State, Charging);

        // Assert
        Assert.Null(estimate.UnknownReason);
    }

    [Fact]
    public void WhenTheReadingsOfTheConfiguredCarArriveHoursLate_ThenItIsTheSameCar()
    {
        // Arrange: a reading per hour, each received 3 h after its measurement
        VehicleLevelEstimate? estimate = null;

        // Act
        for (var hour = 0; hour <= 3; hour++)
        {
            var measuredAt = PluggedInAt.AddHours(hour);
            estimate = Estimate(measuredAt.AddHours(3), new VehicleReading(0.1m + hour * 0.14m, measuredAt, true), estimate?.State, Charging);
            Assert.Null(estimate.UnknownReason);
        }

        // Assert
        Assert.Equal(0.8m, estimate?.Level); // 0.52 + 30 kWh * 0.9 / 60 kWh, up to the charge limit
    }

    [Fact]
    public void WhenTheConfiguredCarLosesChargeForWeeksAfterCharging_ThenItIsTheSameCar()
    {
        // Arrange: from 60 % to 78 % in 72 min with a reading every hour, then 1 % less per day
        var chargingTime = TimeSpan.FromMinutes(72);
        var getEnergyUntil = ChargingUntil(chargingTime);
        decimal GetLevel(DateTimeOffset time) =>
            WholePercent(0.6m + getEnergyUntil(time) * 0.9m / Capacity - 0.01m * (decimal)Math.Max(0d, (time - PluggedInAt - chargingTime).TotalDays));

        // Act
        var estimate = Run(TimeSpan.FromDays(40), TimeSpan.FromHours(1), GetLevel, getEnergyUntil);

        // Assert
        Assert.Null(estimate.UnknownReason);
        Assert.True(estimate.Level < 0.5m);
    }

    [Fact]
    public void WhenTheConfiguredCarReportsEveryRiseAfterAPause_ThenItIsTheSameCar()
    {
        // Arrange: 10 min of charging and 10 min of pause, and the rise shows only in the reading of the pause
        decimal GetEnergyUntil(DateTimeOffset time)
        {
            var minutes = (decimal)Math.Max(0d, (time - PluggedInAt).TotalMinutes);
            return 10_000m / 60m * (Math.Floor(minutes / 20m) * 10m + Math.Min(minutes % 20m, 10m));
        }

        decimal GetLevel(DateTimeOffset time) => 0.2m + GetEnergyUntil(time.AddMinutes(-10)) * 0.9m / Capacity;

        // Act
        var estimate = Run(TimeSpan.FromHours(6), TimeSpan.FromMinutes(10), GetLevel, GetEnergyUntil);

        // Assert
        Assert.Null(estimate.UnknownReason);
    }

    [Theory]
    [InlineData(false, 3, true)]
    [InlineData(false, 2, false)] // within the time in which the charger reports the plug in
    [InlineData(false, -60, false)] // from before the plug in
    [InlineData(true, 3, false)]
    [InlineData(null, 3, false)]
    public void WhenTheCarReportsItsPlug_ThenItIsOnlyRuledOutByOneThatIsOutSinceThePlugIn(bool? isPluggedIn, int measuredMinutes, bool isRuledOut)
    {
        // Arrange
        var reading = new VehicleReading(0.2m, PluggedInAt.AddMinutes(measuredMinutes), isPluggedIn);

        // Act
        var estimate = Estimate(PluggedInAt.AddMinutes(30), reading, null, NotCharging);

        // Assert
        Assert.Equal(isRuledOut ? VehicleLevelUnknownReason.NotPluggedIn : null, estimate.UnknownReason);
        Assert.Equal(isRuledOut ? null : 0.2m, estimate.Level);
    }

    [Fact]
    public void WhenTheCarReportsItsUnpluggingBeforeTheCharger_ThenTheLevelStaysKnown()
    {
        // Arrange
        var unpluggedAt = PluggedInAt.AddHours(2);

        // Act
        var first = Estimate(unpluggedAt, new VehicleReading(0.5m, unpluggedAt, false), null, NotCharging);
        var beforeTheChargerReports = Estimate(unpluggedAt.AddMinutes(1), null, first.State, NotCharging);

        // Assert
        Assert.Equal(0.5m, first.Level);
        Assert.Equal(0.5m, beforeTheChargerReports.Level);
    }

    [Fact]
    public void WhenTheCarReportsEveryMinuteThatItIsNotPluggedIn_ThenItIsRuledOutAfterTheReportingDelay()
    {
        // Arrange
        VehicleLevelEstimate? estimate = null;
        var reasons = new List<VehicleLevelUnknownReason?>();

        // Act
        for (var minute = 3; minute <= 6; minute++)
        {
            var now = PluggedInAt.AddMinutes(minute);
            estimate = Estimate(now, new VehicleReading(0.2m, now, false), estimate?.State, NotCharging);
            reasons.Add(estimate.UnknownReason);
        }

        // Assert
        Assert.Equal([null, null, VehicleLevelUnknownReason.NotPluggedIn, VehicleLevelUnknownReason.NotPluggedIn], reasons);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(null, VehicleLevelUnknownReason.NotPluggedIn)]
    [InlineData(false, VehicleLevelUnknownReason.NotPluggedIn)]
    public void WhenTheCarWasNotPluggedIn_ThenOnlyALaterReportOfAPlugTakesThatBack(bool? laterIsPluggedIn, object? expectedReason)
    {
        // Arrange
        var ruledOut = Estimate(PluggedInAt.AddHours(1), new VehicleReading(0.2m, PluggedInAt.AddMinutes(30), false), null, NotCharging);

        // Act
        var later = Estimate(PluggedInAt.AddHours(2), new VehicleReading(0.2m, PluggedInAt.AddHours(2), laterIsPluggedIn), ruledOut.State, NotCharging);

        // Assert
        Assert.Equal(VehicleLevelUnknownReason.NotPluggedIn, ruledOut.UnknownReason);
        Assert.Equal((VehicleLevelUnknownReason?)expectedReason, later.UnknownReason);
    }

    [Theory]
    [InlineData(1, 60)]
    [InlineData(20, 60)]
    [InlineData(300, 60)]
    [InlineData(1, 20 * 24 * 60)] // no report for 20 days
    [InlineData(100, 20 * 24 * 60)]
    public void WhenTheConfiguredCarStandsForWeeksWithASmallConstantPower_ThenItIsTheSameCar(int power, int readingMinutes)
    {
        // Arrange: 1 % less per day
        decimal GetLevel(DateTimeOffset time) => WholePercent(0.65m - 0.01m * GetHours(time) / 24m);

        // Act
        var estimate = Run(TimeSpan.FromDays(60), TimeSpan.FromMinutes(readingMinutes), GetLevel, time => power * GetHours(time));

        // Assert
        Assert.Null(estimate.UnknownReason);
        Assert.Equal(0.05m, estimate.Reading?.Level);
    }

    [Fact]
    public void WhenTheConfiguredCarReportsNothingForWeeksAfterALittleCharging_ThenItIsTheSameCar()
    {
        // Arrange: 8 kWh on the first day, then nothing is heard until 20 % less than expected are measured
        decimal GetEnergyUntil(DateTimeOffset time) => Math.Min(8_000m, 4_000m * GetHours(time));
        var first = Estimate(PluggedInAt, new VehicleReading(0.45m, PluggedInAt), null, GetEnergyUntil);
        var now = PluggedInAt.AddDays(20);

        // Act
        var estimate = Estimate(now, new VehicleReading(0.37m, now), first.State, GetEnergyUntil);

        // Assert
        Assert.Equal(0.37m, estimate.Level);
    }

    [Theory]
    [InlineData(3_700, 3_000, 3, 10)]
    [InlineData(3_700, 3_000, 3, 60)]
    [InlineData(11_000, 6_000, 1, 10)]
    [InlineData(11_000, 6_000, 1, 60)]
    public void WhenTheConfiguredCarHeatsItsBatteryFirst_ThenItIsTheSameCarAgainWhenTheLevelFollows(int power, int heatingPower, int heatingHours, int readingMinutes)
    {
        // Arrange
        decimal GetLevel(DateTimeOffset time) =>
            WholePercent(Math.Min(0.8m, 0.2m + (power * GetHours(time) - heatingPower * Math.Min(GetHours(time), heatingHours)) * 0.9m / Capacity));

        // Act
        var estimates = Play(TimeSpan.FromHours(7), TimeSpan.FromMinutes(readingMinutes), GetLevel, time => power * GetHours(time));

        // Assert
        Assert.Contains(estimates, estimate => estimate.UnknownReason == VehicleLevelUnknownReason.OtherCar);
        Assert.Null(estimates[^1].UnknownReason);
        Assert.Equal(GetLevel(PluggedInAt.AddHours(7)), estimates[^1].Level);
    }

    [Fact]
    public void WhenTheLevelStaysFlatAfterAnotherCarWasFound_ThenItStaysAnotherCar()
    {
        // Arrange
        var getEnergyUntil = ChargingUntil(TimeSpan.FromHours(6));

        // Act
        var estimates = Play(TimeSpan.FromHours(24), TimeSpan.FromMinutes(10), _ => 0.25m, getEnergyUntil);

        // Assert
        var found = estimates.FindIndex(estimate => estimate.UnknownReason is not null);
        Assert.InRange(found, 60, 120);
        Assert.All(estimates.Skip(found), estimate => Assert.Equal(VehicleLevelUnknownReason.OtherCar, estimate.UnknownReason));
    }

    [Fact]
    public void WhenTheConfiguredCarChargesElsewhereWhileTheGuestPauses_ThenTheGuestIsFoundAgain()
    {
        // Arrange: the guest gets 20 points, pauses, and charges again after 4 h. Meanwhile the configured car gets 50 points elsewhere.
        decimal GetEnergyUntil(DateTimeOffset time) => 10_000m * (Math.Min(GetHours(time), 4m / 3m) + Math.Max(0m, GetHours(time) - 4m));
        decimal GetLevel(DateTimeOffset time) => WholePercent(0.2m + 0.5m * Math.Clamp(GetHours(time) - 2m, 0m, 1m));

        // Act
        var estimates = Play(TimeSpan.FromHours(8), TimeSpan.FromMinutes(10), GetLevel, GetEnergyUntil);

        // Assert: its level has risen by more than what the guest got, which takes the first verdict back, but says nothing about later energy.
        Assert.Equal(VehicleLevelUnknownReason.OtherCar, estimates[80].UnknownReason);
        Assert.Null(estimates[4 * 60].UnknownReason);
        Assert.Equal(VehicleLevelUnknownReason.OtherCar, estimates[^1].UnknownReason);
    }

    /// <summary>
    /// Pins the worst case: the configured car is far below its minimum level and reports that from elsewhere, so the guest gets full power until it
    /// is found.
    /// </summary>
    [Theory]
    [InlineData(1, 0.17)]
    [InlineData(10, 0.22)]
    [InlineData(60, 0.46)]
    [InlineData(240, 0.69)]
    public void WhenAGuestChargesByTheLevelOfTheConfiguredCar_ThenItGetsAtMostThisShareOfTheBatteryAtFullPower(int readingMinutes, double largestShare)
    {
        // Arrange
        decimal[] powers = [3_700m, 5_000m, 7_000m, 8_900m, 11_000m];
        decimal[] levels = [0m, 0.05m, 0.1m, 0.2m];
        int[] offsets = [0, readingMinutes / 4, readingMinutes / 2, readingMinutes - 1];

        // Act
        var shares =
            from power in powers
            from level in levels
            from offset in offsets.Distinct()
            select ChargeGuest(power, level, readingMinutes, offset) / Capacity;

        // Assert
        var share = shares.Max();
        Assert.InRange(share, (decimal)largestShare - 0.03m, (decimal)largestShare);
    }

    /// <summary>Returns the energy in Wh that the guest gets at full power in a day. It gets nothing else.</summary>
    private static decimal ChargeGuest(decimal power, decimal level, int readingMinutes, int firstReadingMinute)
    {
        var energies = new List<decimal> { 0m };
        decimal GetEnergyUntil(DateTimeOffset time) => energies[(int)Math.Max(0d, (time - PluggedInAt).TotalMinutes)];

        var reading = new VehicleReading(level, PluggedInAt.AddMinutes(firstReadingMinute - readingMinutes));
        var state = new VehicleLevelState();
        for (var minute = 0; minute < 24 * 60; minute++)
        {
            var now = PluggedInAt.AddMinutes(minute);
            if (minute >= firstReadingMinute && (minute - firstReadingMinute) % readingMinutes == 0)
            {
                reading = new VehicleReading(level, now);
            }

            var estimate = Estimate(now, reading, state, GetEnergyUntil);
            state = estimate.State;
            energies.Add(energies[^1] + (estimate.RequestsFastPower ? power / 60m : 0m));
        }

        return energies[^1];
    }
}
