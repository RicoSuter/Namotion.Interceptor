using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Vehicles;
using HomeBlaze.Samples.Charging;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Samples;

/// <summary>
/// The car of a <see cref="SimulatedCharger"/>, as its app shows it. It reports every <see cref="SimulatedCharger.CarReportInterval"/>, also on the way,
/// where it already has the level that it comes home with.
/// </summary>
[DisplayName("Simulated car")]
[SubjectIcon("DirectionsCar")]
[ExcludeFromCreation]
[InterceptorSubject]
public partial class SimulatedCar : IVehicleChargingState, IVehicleBatteryCapacityState, ILastUpdatedProvider, ITitleProvider, IIconProvider
{
    // Cars estimate their battery a few percent too low.
    private const decimal EstimatedShare = 0.97m;

    /// <inheritdoc />
    public partial string? Title { get; internal set; }

    /// <inheritdoc />
    public string? IconName => "DirectionsCar";

    /// <inheritdoc />
    public partial decimal? BatteryLevel { get; internal set; }

    /// <inheritdoc />
    public partial bool? IsPluggedIn { get; internal set; }

    /// <inheritdoc />
    public partial bool? IsCharging { get; internal set; }

    /// <inheritdoc />
    /// <remarks>Null, because the car does not tell it.</remarks>
    public bool? IsWaitingForPower => null;

    /// <inheritdoc />
    /// <remarks>Null, because the car does not tell it.</remarks>
    public decimal? ChargingPower => null;

    /// <inheritdoc />
    /// <remarks>Null, because the car does not tell it.</remarks>
    public decimal? MaximumChargingPower => null;

    /// <inheritdoc />
    public partial decimal? ChargeLimit { get; internal set; }

    /// <inheritdoc />
    /// <remarks>Null, because the car does not tell it.</remarks>
    public TimeSpan? RemainingChargingTime => null;

    /// <inheritdoc />
    /// <remarks>Null, because the car does not tell it.</remarks>
    public decimal? Range => null;

    /// <inheritdoc />
    public partial decimal? EstimatedBatteryCapacity { get; internal set; }

    /// <summary>
    /// When the car has last reported its level and its plug.
    /// </summary>
    [State(Position = 360)]
    public partial DateTimeOffset? LastUpdated { get; internal set; }

    /// <summary>
    /// Shows what the car has reported.
    /// </summary>
    /// <param name="options">The properties of the car.</param>
    /// <param name="report">The report.</param>
    /// <param name="measuredAt">The time of the report by the clock.</param>
    internal void Apply(ChargerOptions options, CarReport report, DateTimeOffset measuredAt)
    {
        ChargeLimit = 1m;
        EstimatedBatteryCapacity = decimal.Round(options.CarCapacity * EstimatedShare, 0);
        using (SubjectChangeContext.WithChangedTimestamp(measuredAt))
        {
            BatteryLevel = decimal.Round(report.Level, 3);
            IsPluggedIn = report.IsPluggedIn;
            IsCharging = report.IsCharging;
        }

        // Last, as it says when the values before were measured.
        LastUpdated = measuredAt;
    }
}
