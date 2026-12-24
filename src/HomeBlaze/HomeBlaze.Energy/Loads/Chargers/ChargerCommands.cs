using System.Runtime.ExceptionServices;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Devices.Energy;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Loads.Chargers;

/// <summary>
/// Brings one charger one step closer to a setpoint. Created for each setpoint, it keeps nothing.
/// </summary>
internal sealed class ChargerCommands
{
    private readonly IVehicleChargerState _charger;
    private readonly IVehicleChargerController _controller;
    private readonly IVehicleChargerCurrentLimitController _limitController;
    private readonly ChargerCommandLimits _limits;
    private readonly Func<LoadChanges, CancellationToken, Task> _saveChangesAsync;
    private readonly string? _serialNumber;
    private readonly string? _problem;

    private LoadChanges _saved;
    private ChargerChanges? _changes;

    /// <summary>
    /// Creates the commands of one setpoint.
    /// </summary>
    /// <param name="charger">The charger, for which <see cref="IsSteerable"/> must be true.</param>
    /// <param name="limits">How the charger can be steered.</param>
    /// <param name="changes">The last saved changes of the charger.</param>
    /// <param name="saveChangesAsync">Saves the changes each time they differ from the last ones.</param>
    public ChargerCommands(
        IVehicleChargerState charger, ChargerCommandLimits limits, LoadChanges changes, Func<LoadChanges, CancellationToken, Task> saveChangesAsync)
    {
        _charger = charger;
        _controller = (IVehicleChargerController)charger;
        _limitController = (IVehicleChargerCurrentLimitController)charger;
        _limits = limits;
        _saveChangesAsync = saveChangesAsync;
        _saved = changes;
        _serialNumber = ChargerReading.GetSerialNumber(charger);
        _changes = ChargerChanges.Read(changes, _serialNumber, limits.TimeProvider.GetUtcNow(), out _problem);
    }

    /// <summary>
    /// Whether a command was sent, accepted or not.
    /// </summary>
    public bool HasSent { get; private set; }

    /// <summary>
    /// Whether a charger has what is needed to steer it and to give it back.
    /// </summary>
    public static bool IsSteerable(IVehicleChargerState charger) =>
        charger is IVehicleChargerController and IVehicleChargerCurrentLimitController and IVehicleChargerCurrentLimitState and ILastUpdatedProvider;

    /// <summary>
    /// Gives the charger back. Does nothing when it was not steered.
    /// </summary>
    /// <exception cref="InvalidOperationException">The charger is offline or a command failed.</exception>
    public async Task RestoreAsync(CancellationToken cancellationToken)
    {
        ThrowIfReplaced();
        var errors = new List<Exception>();
        if (_problem is not null)
        {
            errors.Add(new InvalidOperationException(_problem));
        }

        var reading = Observe();
        var isLeft = _changes is { } steered && !IsRestored(steered, reading);
        if (isLeft && reading.IsPluggedIn is null)
        {
            errors.Add(new InvalidOperationException(ChargerReadiness.Get(reading).Reason));
        }
        else if (isLeft)
        {
            // First, because a car with too little current is better than one without.
            await TryAsync(() => ResumeAsync(reading, errors, cancellationToken)).ConfigureAwait(false);
            await TryAsync(() => RestoreCurrentAsync(reading, errors, cancellationToken)).ConfigureAwait(false);
            reading = Observe();
        }

        _changes = _changes is { } left && IsRestored(left, reading) ? null : _changes;
        await TryAsync(() => SaveAsync(cancellationToken)).ConfigureAwait(false);
        if (errors.Count == 1)
        {
            ExceptionDispatchInfo.Throw(errors[0]);
        }

        if (errors.Count > 1)
        {
            throw new InvalidOperationException(string.Join(" ", errors.Select(error => error.Message)), new AggregateException(errors));
        }

        async Task TryAsync(Func<Task> step)
        {
            try
            {
                await step().ConfigureAwait(false);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                errors.Add(exception);
            }
        }
    }

    /// <summary>
    /// Pauses charging, unless the car draws nothing anyway.
    /// </summary>
    /// <exception cref="InvalidOperationException">The charger cannot be steered now, or a command failed.</exception>
    public async Task SwitchOffAsync(CancellationToken cancellationToken)
    {
        var (reading, taken) = await PrepareAsync(cancellationToken).ConfigureAwait(false);
        if (taken is null || !MustPause(taken, reading))
        {
            return;
        }

        await SendPauseAsync(taken, isPaused: true, errors: null, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Lets the car charge with at most a current, unless its owner has paused it and that is kept.
    /// </summary>
    /// <param name="amperes">The current per phase in A, from the lowest one that the charger can offer.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="InvalidOperationException">The charger cannot be steered now, or a command failed.</exception>
    public async Task ChargeAsync(int amperes, CancellationToken cancellationToken)
    {
        var (reading, taken) = await PrepareAsync(cancellationToken).ConfigureAwait(false);
        if (taken is null)
        {
            return;
        }

        // Any current that is sent now would hide the one of the owner for good.
        if (taken.IsOwnerCurrentUncertain(_limits.ReportingDelay))
        {
            return;
        }

        // What the owner has set can be what protects the fuse.
        var target = _limits.CanExceedOwner ? amperes : Math.Min(amperes, taken.OwnerCurrent ?? amperes);
        var known = taken.GetKnownCurrent(reading, _limits.ReportingDelay);
        if (MustResume(taken, reading))
        {
            await StartAsync(taken, reading, known, target, cancellationToken).ConfigureAwait(false);
        }
        else if (MustSet(taken.Current, known, target))
        {
            await SendCurrentAsync(taken, target, errors: null, cancellationToken).ConfigureAwait(false);
        }
    }

    // The car must not start before two readings show a current that is low enough: the first one can be an old state that is shown once more.
    private async Task StartAsync(ChargerChanges taken, ChargerReading reading, int? known, int target, CancellationToken cancellationToken)
    {
        if (known <= target)
        {
            if (taken.Current is not null && !taken.IsConfirmed(known.Value, reading, _limits.ReportingDelay))
            {
                return;
            }

            await SendPauseAsync(taken, isPaused: false, errors: null, cancellationToken).ConfigureAwait(false);
            if (known < target)
            {
                await SendCurrentAsync(_changes ?? taken, target, errors: null, cancellationToken).ConfigureAwait(false);
            }
        }
        else if (known is not null || taken.Current is not { IsAccepted: true } last || last.Value > target)
        {
            // Not for one that is low enough and only not shown yet, because each new one would have to be shown again.
            await SendCurrentAsync(taken, target, errors: null, cancellationToken).ConfigureAwait(false);
        }
    }

    // Returns null as changes without a car, which is no error.
    private async Task<(ChargerReading Reading, ChargerChanges? Changes)> PrepareAsync(CancellationToken cancellationToken)
    {
        ThrowIfReplaced();
        if (_problem is not null)
        {
            await SaveAsync(cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(_problem);
        }

        var readiness = ChargerReadiness.Get(ChargerReading.Read(_charger));
        if (readiness.IsReady == true)
        {
            _changes ??= new ChargerChanges { SerialNumber = _serialNumber };
        }

        var reading = Observe();
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        if (reading is { IsConnected: true, IsPluggedIn: false })
        {
            return (reading, null);
        }

        return readiness.IsReady == true ? (reading, _changes) : throw new InvalidOperationException(readiness.Reason);
    }

    private ChargerReading Observe()
    {
        // Compared after the values, because they are gone before another serial number shows.
        var reading = ChargerReading.Read(_charger);
        if (!IsSameCharger())
        {
            return ChargerReading.Unknown;
        }

        _changes = _changes?.Observe(reading, _limits.ReportingDelay, _limits.TimeProvider.GetUtcNow());
        return reading;
    }

    // The changes can belong to another one, because the serial number can change before the call begins.
    private bool IsSameCharger() =>
        ChargerReading.GetSerialNumber(_charger) == _serialNumber && (_changes is null || _changes.BelongTo(_serialNumber));

    private void ThrowIfReplaced()
    {
        if (!IsSameCharger())
        {
            throw new InvalidOperationException("The serial number of the wallbox has changed, so that another wallbox would have got the command. It was not sent.");
        }
    }

    private bool MustPause(ChargerChanges taken, ChargerReading reading) => taken.GetKnownPause(reading, _limits.ReportingDelay) switch
    {
        // A resume that failed can still have taken effect, and after an outage a cloud can show an old state once more.
        true => taken.Pause is { Value: false, IsAccepted: false },
        null => taken.Pause is not { Value: true, IsAccepted: true },
        false => reading.IsCharging != false || reading.IsWaitingForPower == true
    };

    private bool MustResume(ChargerChanges taken, ChargerReading reading) =>
        (taken.Pause is not null || !_limits.KeepsPauseOfOwner)
        && (taken.GetKnownPause(reading, _limits.ReportingDelay) ?? taken.Pause is { Value: true } or { IsAccepted: false });

    private static bool MustSet(SentCommand<int>? last, int? known, int target) => known is { } current
        ? current != target
        : last is not { IsAccepted: true } || last.Value != target;

    private bool IsRestored(ChargerChanges steered, ChargerReading reading) =>
        steered.Pause is null
        && (GetRestoredCurrent(steered) is not { } current || steered.IsConfirmed(current, reading, _limits.ReportingDelay));

    // Null when no current was sent. The installation can allow less than at the take over.
    private int? GetRestoredCurrent(ChargerChanges steered) => steered is { Current: not null, OwnerCurrent: { } current }
        ? Math.Min(current, _limits.AvailableCurrent ?? current)
        : null;

    // In every call and whatever the state is, unless the charger shows that it is not paused: a pause that failed can still take effect, and a locked
    // charger can keep one.
    private Task ResumeAsync(ChargerReading reading, List<Exception> errors, CancellationToken cancellationToken) =>
        _changes is { Pause: not null } steered && steered.GetKnownPause(reading, _limits.ReportingDelay) != false
            ? SendPauseAsync(steered, isPaused: false, errors, cancellationToken)
            : Task.CompletedTask;

    private Task RestoreCurrentAsync(ChargerReading reading, List<Exception> errors, CancellationToken cancellationToken)
    {
        if (_changes is not { } steered || GetRestoredCurrent(steered) is not { } current || steered.IsOwnerCurrentUncertain(_limits.ReportingDelay))
        {
            return Task.CompletedTask;
        }

        return MustSet(steered.Current, steered.GetKnownCurrent(reading, _limits.ReportingDelay), current)
            ? SendCurrentAsync(steered, current, errors, cancellationToken)
            : Task.CompletedTask;
    }

    private Task SendPauseAsync(ChargerChanges before, bool isPaused, List<Exception>? errors, CancellationToken cancellationToken)
    {
        var command = SentCommand<bool>.Send(before.Pause, isPaused, _limits.TimeProvider.GetUtcNow());
        return SendAsync(
            before.WithSentPause(command),
            () => isPaused ? _controller.PauseChargingAsync(cancellationToken) : _controller.ResumeChargingAsync(cancellationToken),
            (sent, isAccepted) => sent with { Pause = command.Complete(isAccepted, _limits.TimeProvider.GetUtcNow()) },
            errors,
            cancellationToken);
    }

    private Task SendCurrentAsync(ChargerChanges before, int amperes, List<Exception>? errors, CancellationToken cancellationToken)
    {
        var command = SentCommand<int>.Send(before.Current, amperes, _limits.TimeProvider.GetUtcNow());
        return SendAsync(
            before.WithSentCurrent(command),
            () => SetCurrentAsync(amperes, cancellationToken),
            (sent, isAccepted) => sent with { Current = command.Complete(isAccepted, _limits.TimeProvider.GetUtcNow()) },
            errors,
            cancellationToken);
    }

    private async Task SetCurrentAsync(int amperes, CancellationToken cancellationToken)
    {
        try
        {
            await _limitController.SetChargingCurrentLimitAsync(amperes, cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidOperationException($"The wallbox does not accept {amperes} A: {exception.Message}", exception);
        }
    }

    // With a list for errors, the command is also sent when saving fails: what is already saved is enough to give the charger back.
    private async Task SendAsync(
        ChargerChanges planned,
        Func<Task> send,
        Func<ChargerChanges, bool, ChargerChanges> complete,
        List<Exception>? errors,
        CancellationToken cancellationToken)
    {
        ThrowIfReplaced();
        _changes = planned;
        try
        {
            await SaveAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (errors is not null && !cancellationToken.IsCancellationRequested)
        {
            errors.Add(exception);
        }

        ExceptionDispatchInfo? failure = null;
        HasSent = true;
        try
        {
            ThrowIfReplaced();
            await send().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            failure = ExceptionDispatchInfo.Capture(exception);
        }

        // Also after a failure, because the command can have taken effect until now.
        _changes = complete(planned, failure is null);
        try
        {
            await SaveAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (failure is not null || (errors is not null && !cancellationToken.IsCancellationRequested))
        {
            errors?.Add(exception);
        }

        failure?.Throw();
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        var current = ChargerChanges.Write(_changes);
        if (current != _saved)
        {
            await _saveChangesAsync(current, cancellationToken).ConfigureAwait(false);
            _saved = current;
        }
    }
}
