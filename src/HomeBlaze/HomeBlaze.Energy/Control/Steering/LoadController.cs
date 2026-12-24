using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Energy.Control.Steering;

/// <summary>
/// Brings one device to what is asked of it, with few calls, one at a time and in the background.
/// </summary>
internal sealed class LoadController
{
    // Both leave enough of the time that all has when the host stops.
    private static readonly TimeSpan StopWaitingTime = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan StopCancellationTime = TimeSpan.FromSeconds(1);

    private readonly DeviceMemory _memory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly RetryRule _retry;
    private LoadCall? _call;
    private string? _loggedProblem;
    private bool _isRepetitionNeeded;
    private bool _hasLoggedSerialNumber;

    /// <summary>
    /// Creates the controller of a device.
    /// </summary>
    /// <param name="memory">What is known about the device.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger of the manager.</param>
    public LoadController(DeviceMemory memory, TimeProvider timeProvider, ILogger logger)
    {
        _memory = memory;
        _timeProvider = timeProvider;
        _logger = logger;
        _retry = new RetryRule(timeProvider);
        if (memory.Current is { SetpointKind: { } kind, SentAt: { } sentAt })
        {
            LastCommand = new LoadCommand(new LoadSetpoint(kind, memory.Current.SetpointPower), sentAt);
            _retry.Restore(sentAt);
        }
    }

    /// <summary>
    /// What is known about the device and kept over a restart.
    /// </summary>
    public SavedLoad Saved => _memory.Current;

    /// <summary>
    /// What the load has changed at the device.
    /// </summary>
    public LoadChanges Changes => _memory.Current.GetChanges();

    /// <summary>
    /// The last setpoint that can have reached the device, or null without one.
    /// </summary>
    public LoadCommand? LastCommand { get; private set; }

    /// <summary>
    /// The setpoint of the last call that did not fail, also when the device needed no command for it, or null without one.
    /// </summary>
    public LoadSetpoint? AppliedSetpoint { get; private set; }

    /// <summary>
    /// The last setpoint with the one of a running call, which counts from now on as long as the call runs.
    /// </summary>
    public LoadCommand? CurrentCommand => _call is { } call ? new LoadCommand(call.Setpoint, _timeProvider.GetUtcNow()) : LastCommand;

    /// <summary>
    /// Whether a call runs.
    /// </summary>
    public bool IsCalling => _call is not null;

    /// <summary>
    /// How many calls have failed in a row.
    /// </summary>
    public int Failures => _retry.Failures;

    /// <summary>
    /// How many calls in a row have failed because the changes of the load could not be saved.
    /// </summary>
    public int SavingFailures { get; private set; }

    /// <summary>
    /// What went wrong with the last call, or null.
    /// </summary>
    public string? Problem { get; private set; }

    /// <summary>
    /// Whether nothing is left to do for the device when it is not steered anymore.
    /// </summary>
    public bool IsGivenBack => _call is null && !HasOpenChanges;

    /// <summary>
    /// What the load can do now and what it says about its changes.
    /// </summary>
    public LoadControlStatus Status { get; private set; } =
        new(PowerModel: null, IsSwitchedOffByOthers: false, IsLimitChangedByOthers: false, IsSwitchedOff: false);

    /// <summary>
    /// Whether something is left at the device that must be undone, so that it is asked to run by itself until this is false. The only place that decides it.
    /// </summary>
    public bool HasOpenChanges => Saved.HasChanges;

    /// <summary>
    /// Completes when no call runs anymore.
    /// </summary>
    public Task Completion => _call?.Completion ?? Task.CompletedTask;

    /// <summary>
    /// Changes what is kept over a restart. An error is only logged, because it is tried again.
    /// </summary>
    public void Update(Func<SavedLoad, SavedLoad> change)
    {
        try
        {
            _memory.Update(change);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ReportProblem(exception, DescribeSaving(exception));
        }
    }

    /// <summary>
    /// Takes what the load can do now and what its device has shown.
    /// </summary>
    /// <param name="load">The load.</param>
    public void Observe(ISteeredLoad load)
    {
        Status = load.GetControlStatus(Changes);
        if (Status.SerialNumberError is { } error && !_hasLoggedSerialNumber)
        {
            _hasLoggedSerialNumber = true;
            _logger.LogWarning(error, "The serial number of {Device} cannot be read, so the energy manager leaves it alone.", Saved.DevicePath);
        }

        // A running call saves what it has seen itself.
        if (_call is null && Status.ObservedChanges is { } observed && observed != Changes)
        {
            Update(saved => saved with { Changes = observed.Data });
        }
    }

    /// <summary>
    /// Takes the result of the running call, if it has ended.
    /// </summary>
    public void CompleteCall()
    {
        if (_call is { } call && call.FindResult() is { } result)
        {
            _call = null;
            Complete(call, result);
        }
    }

    /// <summary>
    /// Forgets failed calls, because the device can be reached again or somebody has changed what is asked of it.
    /// </summary>
    public void ForgetFailures()
    {
        _isRepetitionNeeded |= Failures > 0;
        _retry.Reset();
    }

    /// <summary>
    /// Forgets what went wrong, because it was with another car.
    /// </summary>
    public void ForgetProblem() => (Problem, _loggedProblem) = (null, null);

    /// <summary>
    /// Asks for a setpoint. Call it again in every cycle: it only sends something when it is needed and not too early.
    /// </summary>
    /// <param name="load">The load, or null while its device is missing.</param>
    /// <param name="setpoint">The setpoint.</param>
    /// <param name="changeInterval">The least time between two calls.</param>
    /// <param name="readAt">When the device was last asked for its values, or null when they are not known.</param>
    /// <param name="hasSettled">Whether the device has settled after the last command.</param>
    public void Ask(ISteeredLoad? load, LoadSetpoint setpoint, TimeSpan changeInterval, DateTimeOffset? readAt, bool hasSettled)
    {
        if (_call is not null || load is null || (setpoint.Kind == LoadSetpointKind.Normal && !HasOpenChanges))
        {
            return;
        }

        if (MayCall(setpoint, changeInterval, readAt, hasSettled))
        {
            _call = new LoadCall(load, setpoint, _memory, _timeProvider);
        }
    }

    /// <summary>
    /// Gives the device back at once, because the host stops. Does not wait until the device has shown it: that is left to the next start.
    /// </summary>
    /// <param name="load">The load, or null when its device is missing.</param>
    /// <param name="cancellationToken">Ends the waiting.</param>
    public async Task GiveBackNowAsync(ISteeredLoad? load, CancellationToken cancellationToken)
    {
        if (_call is { } running)
        {
            // A command in the middle is better ended than cut off, because a later one could overtake it.
            if (!await WaitAsync(running, StopWaitingTime, cancellationToken).ConfigureAwait(false))
            {
                running.Cancel();
                await WaitAsync(running, StopCancellationTime, cancellationToken).ConfigureAwait(false);
            }

            _call = null;
            Complete(running, running.FindResult() ?? running.Abandon());
        }

        // The last call can have been the first one for this device, so what it has changed is not part of the status yet.
        Status = load?.GetControlStatus(Changes) ?? Status;
        if (HasOpenChanges && load is not null)
        {
            var call = _call = new LoadCall(load, LoadSetpoint.Normal, _memory, _timeProvider);
            await using (cancellationToken.Register(call.Cancel).ConfigureAwait(false))
            {
                await WaitAsync(call, System.Threading.Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            }

            _call = null;
            Complete(call, call.FindResult() ?? call.Abandon());
        }
    }

    private bool MayCall(LoadSetpoint setpoint, TimeSpan changeInterval, DateTimeOffset? readAt, bool hasSettled)
    {
        var isGivingBack = setpoint.Kind == LoadSetpointKind.Normal;
        var isLastGivenBack = LastCommand?.Setpoint.Kind == LoadSetpointKind.Normal;
        if (LastCommand is not { } last || _isRepetitionNeeded || isGivingBack != isLastGivenBack)
        {
            // A device that refuses to be steered is given back soon, and the other way round.
            return _retry.AllowsChange(isGivingBack ? TimeSpan.Zero : changeInterval);
        }

        if (Failures == 0 && setpoint != last.Setpoint)
        {
            return _retry.AllowsChange(changeInterval);
        }

        // Every command holds the other loads while this one settles, so the next one waits for that.
        return _retry.AllowsRepetition(changeInterval, isGivingBack) && (isGivingBack ? CanShowGivenBack(last, readAt) : hasSettled);
    }

    // Giving back again before a reading can show the result would only send the same command again.
    private bool CanShowGivenBack(LoadCommand last, DateTimeOffset? readAt) =>
        Failures > 0 || readAt >= last.SentAt + Saved.ReportingDelay || _retry.SinceLastSent >= 2 * Saved.ReportingDelay;

    private void Complete(LoadCall call, LoadCallResult result)
    {
        call.Dispose();
        _isRepetitionNeeded = false;
        SavingFailures = result.IsSavingError ? SavingFailures + 1 : 0;
        _retry.Add(result, isRepeated: LastCommand?.Setpoint == result.Setpoint);
        if (result.WasSent)
        {
            LastCommand = new LoadCommand(result.Setpoint, result.EndedAt);
        }

        // A call that sent nothing has only noted its setpoint.
        Update(saved => saved with
        {
            SetpointKind = LastCommand?.Setpoint.Kind,
            SetpointPower = LastCommand?.Setpoint.Power ?? 0m,
            SentAt = LastCommand?.SentAt
        });

        if (result.Error is { } error)
        {
            ReportProblem(error, result.IsSavingError ? DescribeSaving(error) : Describe(error));
        }
        else
        {
            AppliedSetpoint = result.Setpoint;
            ForgetProblem();
        }
    }

    private static string Describe(Exception error) => error is OperationCanceledException ? "The device does not answer." : error.Message;

    private static string DescribeSaving(Exception error) => $"The state of the device cannot be saved, so it is not controlled. {error.Message}";

    // It is tried again and again, so the same error would fill the log. That the serial number cannot be read is already there.
    private void ReportProblem(Exception exception, string message)
    {
        Problem = message;
        if (_loggedProblem != message && Status.SerialNumberError is null)
        {
            _loggedProblem = message;
            _logger.LogWarning(exception, "The energy manager could not control {Device}: {Message}", Saved.DevicePath, message);
        }
    }

    private async Task<bool> WaitAsync(LoadCall call, TimeSpan timeout, CancellationToken cancellationToken)
    {
        await ((Task)call.Completion).WaitAsync(timeout, _timeProvider, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return call.Completion.IsCompleted;
    }
}
