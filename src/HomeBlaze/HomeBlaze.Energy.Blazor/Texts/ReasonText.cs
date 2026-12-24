using System.Collections.Frozen;
using HomeBlaze.Energy.Allocation.Decisions;

namespace HomeBlaze.Energy.Blazor.Texts;

/// <summary>The reasons of the decisions as sentences for the owner, also listed in the documentation of the energy manager.</summary>
internal static class ReasonText
{
    /// <summary>The reason of a car that charges although there is too little surplus, as long as this is too short to announce a stop.</summary>
    public const string ShortDeficit = "There is too little spare solar power at the moment. The car would keep charging for now.";

    /// <summary>The reason of a real car that did not charge although the energy manager let it.</summary>
    public const string Unused = "It could have charged, but the car took no power.";

    /// <summary>The reason of a car that is full now.</summary>
    public const string Full = "With the energy manager, the car would already have all the energy that it probably needs.";

    /// <summary>The reasons with which the energy manager lets a car wait. With any other one it may charge.</summary>
    public static readonly FrozenSet<LoadReasonKind> Waiting = new[]
    {
        LoadReasonKind.SwitchedOff, LoadReasonKind.WaitingForSurplus, LoadReasonKind.StartingSoon, LoadReasonKind.WaitingAfterStop, LoadReasonKind.LimitedByCircuit
    }.ToFrozenSet();

    private const string Until = "{until}";
    private const string From = "{from}";
    private const string GridAllowance = "{the grid}";

    // Where the simulated one says what would happen.
    private static readonly FrozenDictionary<LoadReasonKind, string> LiveSentences = new Dictionary<LoadReasonKind, string>
    {
        [LoadReasonKind.SwitchedOff] = "It is set to \"Never charge\".",
        [LoadReasonKind.Normal] = "It is set to \"At once, as today\".",
        [LoadReasonKind.OnGridAllowance] = "The spare solar power is not enough alone, {the grid} adds the rest that you allow.",
        [LoadReasonKind.OnBattery] = "There is too little spare solar power, but the house battery is full enough to help.",
        [LoadReasonKind.StartingSoon] = "It starts {until} if the sun stays.",
        [LoadReasonKind.StoppingSoon] = "There is too little spare solar power. It pauses {until} unless the sun comes back.",
        [LoadReasonKind.KeptRunning] =
            "There is too little spare solar power, but it has just started and first charges for some minutes. It can pause {from}.",
        [LoadReasonKind.WaitingAfterStop] = "It has just paused and first waits for some minutes. It can start {from}.",
        [LoadReasonKind.LimitedByCircuit] = "The shared cable has no room for more.",
        [LoadReasonKind.DrawsLess] = "The car takes less than it could get, for example because it is nearly full."
    }.ToFrozenDictionary();

    // What an end announces is an intention in the past, because the sun can have changed it.
    private static readonly FrozenDictionary<LoadReasonKind, (string Present, string Past)> Sentences = new Dictionary<LoadReasonKind, (string Present, string Past)>
    {
        // Settings stay in the present, because the simulation uses the current ones for all days.
        [LoadReasonKind.SwitchedOff] = (
            "Charging is switched off in the settings.",
            "Charging is switched off in the settings."),
        [LoadReasonKind.NotReady] = (
            "No car is plugged in.",
            "No car was plugged in."),
        [LoadReasonKind.Normal] = (
            "This wallbox is set to charge at once, with or without the energy manager.",
            "This wallbox is set to charge at once, with or without the energy manager."),
        [LoadReasonKind.Fast] = (
            "This wallbox is set to full power, also from the grid.",
            "This wallbox is set to full power, also from the grid."),
        [LoadReasonKind.BelowMinimumLevel] = (
            "The car is below the level that it should always have.",
            "The car was below the level that it should always have."),
        [LoadReasonKind.UnknownLevel] = (
            "The level of the car is not known, and you have chosen that it charges at once then.",
            "The level of the car was not known, and you have chosen that it charges at once then."),
        [LoadReasonKind.OnSurplus] = (
            "There is enough spare solar power.",
            "There was enough spare solar power."),
        [LoadReasonKind.OnGridAllowance] = (
            "The spare solar power is not enough alone, {the grid} would add the rest that you allow.",
            "The spare solar power was not enough alone, {the grid} added the rest that you allow."),
        [LoadReasonKind.OnBattery] = (
            "There is too little spare solar power, but the house battery would be full enough to help.",
            "There was too little spare solar power, but the house battery was full enough to help."),
        [LoadReasonKind.WaitingForSurplus] = (
            "There is not enough spare solar power.",
            "There was not enough spare solar power."),
        [LoadReasonKind.StartingSoon] = (
            "Would start {until} if the sun stays.",
            "It was to start {until} if the sun stayed."),
        [LoadReasonKind.StoppingSoon] = (
            "There is too little spare solar power. Would stop {until} unless the sun comes back.",
            "There was too little spare solar power. It was to stop {until} unless the sun came back."),
        [LoadReasonKind.KeptRunning] = (
            "There is too little spare solar power, but after its start it would first charge for some minutes. Could stop {until}.",
            "There was too little spare solar power, but it had just started and first charged for some minutes. It was allowed to stop {until}."),

        // Not that there is surplus again: a charger that is set to keep charging slowly needs none to start.
        [LoadReasonKind.WaitingAfterStop] = (
            "After its stop it would first pause for some minutes. Could start {until}.",
            "It had just stopped and first paused for some minutes. It was allowed to start {until}."),
        [LoadReasonKind.KeptAtMinimum] = (
            "There is too little spare solar power, but this wallbox is set to keep charging slowly.",
            "There was too little spare solar power, but this wallbox is set to keep charging slowly."),
        [LoadReasonKind.LimitedByCircuit] = (
            "The shared cable would have no room for more.",
            "The shared cable had no room for more."),
        [LoadReasonKind.DrawsLess] = (
            "The car would take less than it could get, for example because it is nearly full.",
            "The car took less than it could get, for example because it was nearly full.")
    }.ToFrozenDictionary();

    /// <summary>Describes a reason that applies now.</summary>
    /// <param name="kind">The reason.</param>
    /// <param name="until">The time at which the delay behind the reason ends, or null when it is unknown or the reason has none.</param>
    /// <param name="hasBattery">Whether the house has a battery, which supplies what the owner allows from the grid before the grid does.</param>
    /// <exception cref="ArgumentOutOfRangeException">The kind has no sentence.</exception>
    public static string Describe(LoadReasonKind kind, string? until, bool hasBattery) => Fill(Get(kind).Present, until, hasBattery);

    /// <summary>Describes why the energy manager really lets a wallbox charge or wait now.</summary>
    /// <inheritdoc cref="Describe" path="/param"/>
    /// <inheritdoc cref="Describe" path="/exception"/>
    public static string DescribeLive(LoadReasonKind kind, string? until, bool hasBattery) => Fill(LiveSentences.GetValueOrDefault(kind, Get(kind).Present), until, hasBattery);

    /// <summary>Describes a reason that applied at an earlier time, or whose end is over.</summary>
    /// <inheritdoc cref="Describe" path="/param"/>
    /// <inheritdoc cref="Describe" path="/exception"/>
    public static string DescribePast(LoadReasonKind kind, string? until, bool hasBattery) => Fill(Get(kind).Past, until, hasBattery);

    /// <summary>
    /// Describes a reason that applied for a longer time, with the delays and short changes of the sun in it. It announces nothing, because what
    /// came next is known.
    /// </summary>
    /// <param name="kind">The reason.</param>
    /// <param name="hasBattery">As for <see cref="Describe"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">The kind has no sentence.</exception>
    public static string DescribeLasting(LoadReasonKind kind, bool hasBattery) => kind switch
    {
        LoadReasonKind.OnSurplus => "It followed the spare solar power.",
        LoadReasonKind.WaitingForSurplus => "There was not enough spare solar power for long enough.",
        LoadReasonKind.StartingSoon => "There was enough spare solar power, but it first had to last for some minutes.",
        LoadReasonKind.StoppingSoon => "There was too little spare solar power, but it kept charging for some minutes.",
        LoadReasonKind.KeptRunning => "There was too little spare solar power, but it had just started and first charged for some minutes.",
        LoadReasonKind.WaitingAfterStop => "It had just stopped and first paused for some minutes.",
        _ => DescribePast(kind, until: null, hasBattery)
    };

    private static (string Present, string Past) Get(LoadReasonKind kind) => Sentences.TryGetValue(kind, out var sentence)
        ? sentence
        : throw new ArgumentOutOfRangeException(nameof(kind), kind, "The reason has no sentence.");

    private static string Fill(string sentence, string? until, bool hasBattery) => sentence
        .Replace(Until, until is null ? "soon" : $"at {until}", StringComparison.Ordinal)
        .Replace(From, until is null ? "soon" : $"from {until} on", StringComparison.Ordinal)
        .Replace(GridAllowance, hasBattery ? "the house battery or the grid" : "the grid", StringComparison.Ordinal);
}
