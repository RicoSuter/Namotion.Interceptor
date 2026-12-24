using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Sessions;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Blazor.Timelines.Stretches;
using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Timelines;

/// <summary>Says what a stretch of a timeline shows.</summary>
/// <param name="timeZone">The zone of the viewer.</param>
/// <param name="names">The names of the chargers.</param>
/// <param name="currency">The currency of the costs, see <see cref="CurrencyText"/>.</param>
/// <param name="hasBattery">Whether the house has a battery.</param>
/// <param name="averageImportPrice">The price of the energy from the house battery.</param>
public sealed class TimelineText(
    ITimeZoneDisplay timeZone, IReadOnlyDictionary<string, string> names, string? currency, bool hasBattery, decimal averageImportPrice)
{
    private const decimal OnlySourceShare = 0.95m;
    private const decimal ComparableEnergyShare = 0.05m;
    private const decimal MostShare = 0.5m;
    private const decimal SteadyPowerShare = 0.9m;

    /// <summary>Whether the house has a battery.</summary>
    public bool HasBattery => hasBattery;

    /// <summary>Whether there is more than one charger, so that their names are needed.</summary>
    public bool HasSeveralLoads => names.Count > 1;

    /// <summary>Describes a stretch with the few words for which a block has room.</summary>
    public static string DescribeShortly(TimelineStretch stretch) => stretch.Kind switch
    {
        StretchKind.Charging => DescribePower(stretch),
        StretchKind.Full => "Full",
        _ => "Waits"
    };

    /// <summary>Describes the power of a charging car. A measured power is never quite still, so a small change is none.</summary>
    public static string DescribePower(TimelineStretch stretch) => stretch.MinimumPower >= SteadyPowerShare * stretch.MaximumPower
        ? EnergyFormat.Power(stretch.AveragePower)
        : EnergyFormat.PowerRange(stretch.MinimumPower, stretch.MaximumPower);

    /// <summary>Describes what the car did.</summary>
    public static string Describe(TimelineStretch stretch)
    {
        return stretch.Kind switch
        {
            StretchKind.Charging => $"{Choose("Charging", "Charged", "Would charge", "Would have charged")} with {DescribePower(stretch)}",
            StretchKind.Full => Choose("Probably full", "Probably full", "Would be full", "Would have been full"),
            _ => Choose("Waiting", "Waited", "Would wait", "Would have waited")
        };

        string Choose(string now, string past, string simulatedNow, string simulatedPast) => (stretch.Source.IsReal, stretch.IsOngoing) switch
        {
            (true, true) => now,
            (true, false) => past,
            (false, true) => simulatedNow,
            _ => simulatedPast
        };
    }

    /// <summary>Describes the pauses of a charging, or returns null without any.</summary>
    public static string? DescribePauses(TimelineStretch stretch)
    {
        var duration = EnergyFormat.Duration(stretch.To - stretch.From - stretch.ChargingTime);
        return stretch.PauseCount switch
        {
            0 => null,
            1 => $"It paused once, for {duration}.",
            var count => $"It paused {count} times, for {duration} in total."
        };
    }

    /// <summary>Gets the name of a charger.</summary>
    public string GetName(string loadId) => names.GetValueOrDefault(loadId, loadId);

    /// <summary>Formats a time of day.</summary>
    public string FormatTime(DateTimeOffset time) => EnergyTime.FormatTime(timeZone, time);

    /// <summary>Describes a stretch completely for those who cannot see its block.</summary>
    public string DescribeName(TimelineStretch stretch)
    {
        var name = $"{GetName(stretch.LoadId)}: {Describe(stretch)}, {DescribeTime(stretch)}";
        return stretch.Kind == StretchKind.Charging ? $"{name}, {EnergyFormat.Energy(stretch.Energy.Total)}, {DescribeSource(stretch)}" : name;
    }

    /// <summary>Describes when the stretch began and ended.</summary>
    public string DescribeTime(TimelineStretch stretch)
    {
        var start = stretch switch
        {
            { BeganBeforeSimulation: true } => $"before {FormatTime(stretch.From)}",
            { BeganBefore: true } => "the day before",
            _ => FormatTime(stretch.From)
        };
        if (stretch.IsOngoing)
        {
            return $"since {start}";
        }

        var from = stretch.BeganBefore ? $"from {start}" : start;
        return $"{from} to {(stretch.ContinuesAfter ? "the next day" : FormatTime(stretch.To))}";
    }

    /// <summary>Describes the energy of a stretch or of a day and its cost.</summary>
    public string DescribeAmount(decimal energy, decimal cost) => $"{EnergyFormat.Energy(energy)}, {EnergyFormat.Money(cost, currency)}";

    /// <inheritdoc cref="DescribeAmount(decimal, decimal)"/>
    public string DescribeAmount(TimelineStretch stretch) => DescribeAmount(stretch.Energy.Total, stretch.GetCost(averageImportPrice));

    /// <summary>Describes a part of a block with its time, its energy and its reason.</summary>
    public string DescribePart(TimelineStretch part)
    {
        var amount = part.Kind == StretchKind.Charging ? $", {DescribeAmount(part)}, {DescribeSource(part)}" : null;
        return $"{DescribeTime(part)}: {Describe(part)}{amount}. {DescribeReason(part)}".TrimEnd();
    }

    /// <summary>Describes the charge level of the car, or returns null when it is not known.</summary>
    public static string? DescribeLevel(TimelineStretch stretch)
    {
        if (stretch is not { Periods: [{ LevelBefore: { } before }, ..] and [.., { LevelAfter: { } after }] })
        {
            return null;
        }

        var (first, last) = (EnergyFormat.Percent(before), EnergyFormat.Percent(after));
        return first == last ? $"At about {last}." : $"From about {first} to about {last}.";
    }

    /// <summary>
    /// Describes what the energy manager saved or would have saved at the cars on a day, or how much less energy they would have left with. Returns null when
    /// the costs cannot be compared, because the cars have got other energy on each side so far or because a wallbox is hidden.
    /// </summary>
    public string? DescribeSaving(DayTimeline timeline)
    {
        var (left, right) = (timeline.Left, timeline.Right);
        if (right.MissingEnergy >= SessionSummary.MinimumMissingEnergy)
        {
            return $"Cars would have left with {EnergyFormat.Energy(right.MissingEnergy)} less on this day";
        }

        var energy = Math.Max(left.Energy.Total, right.Energy.Total);
        if (energy < EnergyFormat.SmallestEnergy
            || Math.Abs(left.Energy.Total - right.Energy.Total) > ComparableEnergyShare * energy
            || timeline.ShownLoadIds.Length < timeline.LoadIds.Length)
        {
            return null;
        }

        var saving = EnergyFormat.RoundMoney(left.Cost, currency) - EnergyFormat.RoundMoney(right.Cost, currency);
        var amount = EnergyFormat.Money(Math.Abs(saving), currency);
        var (cost, saved) = right.IsReal ? ("Cost", "Saved") : ("Would have cost", "Would have saved");
        if (saving == 0m)
        {
            return $"{cost} the same on this day";
        }

        return saving > 0m ? $"{saved} {amount} on this day" : $"{cost} {amount} more on this day";
    }

    /// <summary>Describes whether a column really happened, with the time when this changes.</summary>
    public string DescribeLabel(TimelineColumn column) => column switch
    {
        { Switches: [], BeginsReal: true } => "real",
        { Switches: [] } => "simulated",
        { Switches: [var change], BeginsReal: true } => $"real until {FormatTime(change.Time)}, then simulated",
        { Switches: [var change] } => $"simulated until {FormatTime(change.Time)}, then real",
        _ => "partly real"
    };

    /// <summary>Describes what a switch of the energy manager means for the two sides.</summary>
    public string DescribeSwitch(ManagerSwitch change) => change.IsOn
        ? $"The energy manager was switched on at {FormatTime(change.Time)}. From then on the day with it is real and the day without it is simulated."
        : $"The energy manager was switched off at {FormatTime(change.Time)}. From then on the day without it is real and the day with it is simulated.";

    /// <summary>Describes why the car did this, or returns null when the recording does not say it.</summary>
    public string? DescribeReason(TimelineStretch stretch)
    {
        if (stretch.Session is null)
        {
            return "The wallbox reported no car at this time.";
        }

        if (stretch.Kind == StretchKind.Full)
        {
            var charging = stretch.Source.GetCharging(stretch.Session);
            return stretch.Source.IsReal ? DescribeRealFull(charging) : DescribeSimulatedFull(stretch.Session, charging);
        }

        if (stretch.MainReason is { } reason)
        {
            var sentence = IsUnused(stretch, reason) ? ReasonText.Unused : ReasonText.DescribeLasting(reason, hasBattery);
            return stretch switch
            {
                { HasOtherReasons: false } => sentence,
                { IsMainReasonMostly: true } => $"Most of the time: {sentence}",
                _ => $"The longest of several reasons: {sentence}"
            };
        }

        return stretch is { Source.IsReal: true, Kind: StretchKind.Waiting } ? "The car was plugged in but did not charge. The recording does not say why." : null;
    }

    // Only a real car can take nothing although it may charge.
    private static bool IsUnused(TimelineStretch stretch, LoadReasonKind reason) =>
        stretch is { Source.IsReal: true, Kind: StretchKind.Waiting } && !ReasonText.Waiting.Contains(reason);

    private static string DescribeRealFull(SessionCharging charging) => charging.StartedAt is null
        ? "The car took no power, so it was probably full."
        : "The car had stopped charging, so it was probably full.";

    private static string DescribeSimulatedFull(SessionResult session, SessionCharging charging) => (session.IsPreliminary, charging.StartedAt) switch
    {
        (_, null) => "It really took almost none.",
        (true, _) => "It already had all the energy that it probably needs.",
        _ => "It already had as much energy as it really got."
    };

    private static string DescribeSource(TimelineStretch stretch)
    {
        var (energy, source) = stretch.MainSource switch
        {
            EnergySource.Sun => (stretch.Energy.FromPv, "the sun"),
            EnergySource.Battery => (stretch.Energy.FromBattery, "the house battery"),
            _ => (stretch.Energy.FromGrid, "the grid")
        };
        return (energy / stretch.Energy.Total) switch
        {
            >= OnlySourceShare => $"from {source}",
            >= MostShare => $"mostly from {source}",
            _ => $"the largest part from {source}"
        };
    }
}
