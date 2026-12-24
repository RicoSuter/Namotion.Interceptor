using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Loads.Chargers;

/// <summary>
/// The settings of the owner at a charger that is steered, and the commands that were sent since. It exists from the first setpoint until the charger was
/// given back.
/// </summary>
/// <remarks>
/// What a charger reports can be as old as the reporting delay of the load, so only a later reading shows the result of a command. After an interruption
/// a cloud can also show a much older state once more. So what cannot be corrected later needs two readings that agree: the current of the owner, and that
/// a command was undone. A field that is missing in saved changes counts as empty, so a later version can add fields.
/// The changes belong to one charger. While another one answers at its place, nothing is sent and they stay as they are, because its serial number can just
/// be mistyped.
/// </remarks>
internal sealed record ChargerChanges
{
    private const int CurrentVersion = 1;

    /// <summary>The version of the format. Saved changes without it are damaged.</summary>
    public int Version { get; init; } = CurrentVersion;

    /// <summary>The serial number of the charger, or null when it reports none.</summary>
    public string? SerialNumber { get; init; }

    /// <summary>
    /// The maximum current per phase in A that the owner has set, or null until it is certain. No current is sent before.
    /// </summary>
    public int? OwnerCurrent { get; init; }

    /// <summary>When the reading was requested that made the first <see cref="OwnerCurrent"/> certain.</summary>
    public DateTimeOffset? TakenOverAt { get; init; }

    /// <summary>When the owner has changed it since then, or null.</summary>
    public DateTimeOffset? OwnerCurrentChangedAt { get; init; }

    /// <summary>The ones that the owner had set before <see cref="OwnerCurrent"/>. An old reading can show them again.</summary>
    public int[] FormerOwnerCurrents { get => field ?? []; init; }

    /// <summary>
    /// The currents that the charger can have from a command: all that were sent since two readings have shown the last one before them, and that one.
    /// A reading that shows one of them says nothing about the owner.
    /// </summary>
    public int[] SentCurrents { get => field ?? []; init; }

    /// <summary>The last current that was sent, or null for none.</summary>
    public SentCommand<int>? Current { get; init; }

    /// <summary>The current that a reading has shown which no command explains or which is the result of the last one, or null.</summary>
    public int? SeenCurrent { get; init; }

    /// <summary>
    /// When the first reading was requested that has shown <see cref="SeenCurrent"/>, or the last one that was too early to tell the result of the last command.
    /// </summary>
    public DateTimeOffset? SeenCurrentAt { get; init; }

    /// <summary>The last pause (true) or resume (false) that was sent, or null when the charger is not paused by it anymore.</summary>
    public SentCommand<bool>? Pause { get; init; }

    /// <summary>When the first reading was requested that has shown that the charger is not paused although <see cref="Pause"/> was sent.</summary>
    public DateTimeOffset? SeenRunningAt { get; init; }

    /// <summary>
    /// Whether a command was sent, so that there can be something to undo.
    /// </summary>
    [JsonIgnore]
    public bool HasCommands => Pause is not null || Current is not null;

    /// <summary>
    /// Reads the saved changes. Returns null when there are none. They can belong to another charger, see <see cref="BelongTo"/>.
    /// </summary>
    /// <param name="saved">The saved changes.</param>
    /// <param name="serialNumber">The serial number of the charger, or null when it has none.</param>
    /// <param name="now">The current time.</param>
    /// <param name="problem">What the user must know when the saved changes cannot be used as they are, otherwise null.</param>
    public static ChargerChanges? Read(LoadChanges saved, string? serialNumber, DateTimeOffset now, out string? problem)
    {
        problem = null;
        if (saved == LoadChanges.None)
        {
            return null;
        }

        if (TryRead(saved) is not { } changes)
        {
            // They still prove that the charger was steered, so it can be paused. The current of the owner is lost.
            problem = "The saved changes of the wallbox are damaged. Giving it back resumes charging, but its maximum current stays as it is. Check it.";
            return new ChargerChanges { SerialNumber = serialNumber, Pause = new SentCommand<bool>(true, now, now, IsAccepted: false) };
        }

        return changes;
    }

    /// <summary>
    /// Adds the commands that were sent to a charger while its serial number was not known. What cannot be read adds nothing.
    /// </summary>
    /// <param name="known">The saved changes with the serial number.</param>
    /// <param name="later">The ones without it.</param>
    public static LoadChanges Add(LoadChanges known, LoadChanges later) => (TryRead(known), TryRead(later)) is ({ } changes, { HasCommands: true } added)
        ? Write(changes with
        {
            Pause = added.Pause ?? changes.Pause,
            Current = added.Current ?? changes.Current,
            SentCurrents = [.. changes.SentCurrents.Union(added.SentCurrents)],
            SeenCurrent = null,
            SeenCurrentAt = null,
            SeenRunningAt = null
        })
        : known;

    /// <summary>
    /// Whether the changes are those of a charger with a serial number. A missing one says nothing.
    /// </summary>
    public bool BelongTo(string? serialNumber) => SerialNumber is null || serialNumber is null || SerialNumber == serialNumber;

    private static ChargerChanges? TryRead(LoadChanges changes)
    {
        try
        {
            return string.IsNullOrEmpty(changes.Data)
                || JsonSerializer.Deserialize(changes.Data, ChargerChangesContext.Default.ChargerChanges) is not { Version: > 0 } read
                    ? null
                    : read;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Creates what is saved.
    /// </summary>
    public static LoadChanges Write(ChargerChanges? changes) =>
        changes is null ? LoadChanges.None : new LoadChanges(JsonSerializer.Serialize(changes, ChargerChangesContext.Default.ChargerChanges));

    /// <summary>
    /// Gets the current that the charger has for certain, or null.
    /// </summary>
    public int? GetKnownCurrent(ChargerReading reading, TimeSpan reportingDelay) =>
        reading is { ReadAt: { } readAt, MaximumCurrent: { } current } && Current?.IsAnsweredBy(current, readAt, reportingDelay) != false ? current : null;

    /// <summary>
    /// Gets whether charging is paused for certain, or null.
    /// </summary>
    public bool? GetKnownPause(ChargerReading reading, TimeSpan reportingDelay) =>
        reading is { ReadAt: { } readAt, IsPaused: { } isPaused } && Pause?.IsAnsweredBy(isPaused, readAt, reportingDelay) != false ? isPaused : null;

    /// <summary>
    /// Whether charging is paused because of the manager: it has not resumed it, or that has failed and the charger still shows the pause.
    /// </summary>
    public bool IsPausedByManager(ChargerReading reading) => Pause is { Value: true } || (Pause is { IsAccepted: false } && reading.IsPaused == true);

    /// <summary>
    /// Whether the last reading has shown another current of the owner that is not certain yet, or none is certain at all.
    /// </summary>
    public bool IsOwnerCurrentUncertain(TimeSpan reportingDelay) =>
        OwnerCurrent is null || (SeenCurrent is { } seen && SeenCurrentAt is { } seenAt && IsFromOwner(seen, seenAt, reportingDelay));

    /// <summary>
    /// Whether two readings, both late enough after all commands, show that the charger has a current.
    /// </summary>
    public bool IsConfirmed(int current, ChargerReading reading, TimeSpan reportingDelay) =>
        SeenCurrent == current && reading.ReadAt > SeenCurrentAt && GetKnownCurrent(reading, reportingDelay) == current;

    /// <summary>
    /// Creates the changes before a current is sent.
    /// </summary>
    public ChargerChanges WithSentCurrent(SentCommand<int> command)
    {
        var sent = this with { Current = command, SentCurrents = [.. SentCurrents.Union([command.Value])] };
        return SeenCurrent == command.Value ? sent : sent with { SeenCurrent = null, SeenCurrentAt = null };
    }

    /// <summary>
    /// Creates the changes before a pause or resume is sent.
    /// </summary>
    public ChargerChanges WithSentPause(SentCommand<bool> command) =>
        this with { Pause = command, SeenRunningAt = command.Value ? null : SeenRunningAt };

    /// <summary>
    /// Updates the changes with what the charger reports.
    /// </summary>
    /// <param name="reading">The reading.</param>
    /// <param name="reportingDelay">How old the state in a reading can be.</param>
    /// <param name="now">The current time.</param>
    public ChargerChanges Observe(ChargerReading reading, TimeSpan reportingDelay, DateTimeOffset now)
    {
        var changes = this with { Current = Current?.NotAfter(now), Pause = Pause?.NotAfter(now) };
        return reading.ReadAt is { } readAt
            ? changes.ObservePause(reading, readAt, reportingDelay).ObserveCurrent(reading, readAt, reportingDelay)
            : changes;
    }

    private ChargerChanges ObservePause(ChargerReading reading, DateTimeOffset readAt, TimeSpan reportingDelay)
    {
        if (Pause is null || GetKnownPause(reading, reportingDelay) != false)
        {
            return this with { SeenRunningAt = null };
        }

        // After the second reading, a pause comes from somebody else.
        return readAt > SeenRunningAt ? this with { Pause = null, SeenRunningAt = null } : this with { SeenRunningAt = SeenRunningAt ?? readAt };
    }

    private ChargerChanges ObserveCurrent(ChargerReading reading, DateTimeOffset readAt, TimeSpan reportingDelay)
    {
        if (reading.MaximumCurrent is not { } current)
        {
            return this;
        }

        var isFromOwner = IsFromOwner(current, readAt, reportingDelay);
        if (!isFromOwner && GetKnownCurrent(reading, reportingDelay) is null)
        {
            return this with { SeenCurrent = null, SeenCurrentAt = null };
        }

        if (SeenCurrent != current)
        {
            return this with { SeenCurrent = current, SeenCurrentAt = readAt };
        }

        if (!(readAt > SeenCurrentAt))
        {
            return this;
        }

        // The first of the two readings that agree must be late enough after the last command as well. Otherwise both can show the state before it.
        var changes = WithCertainCurrent(current, readAt, isFromOwner, reportingDelay);
        return Current?.IsAnsweredBy(current, SeenCurrentAt.Value, reportingDelay) == false ? changes with { SeenCurrentAt = readAt } : changes;
    }

    private ChargerChanges WithCertainCurrent(int current, DateTimeOffset readAt, bool isFromOwner, TimeSpan reportingDelay)
    {
        if (current == Current?.Value)
        {
            // It came after all others, so none of them can be shown anymore.
            return this with { SentCurrents = [current] };
        }

        // Just after the take over, it can be the one that the owner had changed just before it.
        var isLatest = TakenOverAt is not { } takenOverAt || readAt - takenOverAt >= reportingDelay;
        return isFromOwner && isLatest ? WithOwnerCurrent(current, readAt) : this;
    }

    private ChargerChanges WithOwnerCurrent(int current, DateTimeOffset readAt) => OwnerCurrent is { } former
        ? this with
        {
            OwnerCurrent = current,
            OwnerCurrentChangedAt = readAt,
            FormerOwnerCurrents = [.. FormerOwnerCurrents.Where(other => other != current && other != former), former]
        }
        : this with { OwnerCurrent = current, TakenOverAt = readAt };

    private bool IsFromOwner(int current, DateTimeOffset readAt, TimeSpan reportingDelay)
    {
        if (OwnerCurrent is null)
        {
            return true;
        }

        if (current == OwnerCurrent || SentCurrents.Contains(current))
        {
            return false;
        }

        // Nobody else can have set a current that was neither sent nor seen before, however old the reading is.
        return !FormerOwnerCurrents.Contains(current) || readAt - OwnerCurrentChangedAt >= reportingDelay;
    }
}
