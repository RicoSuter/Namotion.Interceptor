using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads.Vehicles;
using HomeBlaze.Energy.Results.Publishing;
using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Services;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Simulation;

/// <summary>
/// Keeps the simulation of an energy manager up to date with its configuration and the present.
/// </summary>
/// <param name="manager">The manager with the configuration, which shows the results.</param>
/// <param name="pathResolver">Resolves the paths of the configuration.</param>
/// <param name="timeProvider">The clock with the time zone of the installation.</param>
/// <param name="logger">The logger of the manager.</param>
internal sealed class SimulationWorker(EnergyManager manager, SubjectPathResolver pathResolver, TimeProvider timeProvider, ILogger logger)
{
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan WaitingInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaximumWaitingTime = TimeSpan.FromMinutes(5);

    // A store with a large database needs more than a minute to open it. One that cannot open must not hold the others back for long.
    private static readonly TimeSpan MaximumOpeningTime = TimeSpan.FromMinutes(2);

    private readonly RecordedControl _recordedControl = new(manager);
    private readonly MissingRecipientsMessage _missingRecipients = new(manager);
    private DateTimeOffset _startedAt;
    private DateTimeOffset? _missingSince;
    private string? _missingValuesMessage;

    /// <summary>
    /// Updates the simulation every minute and after every change of the configuration until it is canceled. An error of an update shows in the
    /// status of the manager and does not end it.
    /// </summary>
    /// <param name="getNextChange">Gets a task that completes with the next change of the configuration.</param>
    /// <param name="cancellationToken">Ends the work, without an exception.</param>
    public async Task RunAsync(Func<Task> getNextChange, CancellationToken cancellationToken)
    {
        _startedAt = timeProvider.GetUtcNow();
        var runner = new SimulationRunner(GetHistoryStores);
        while (!cancellationToken.IsCancellationRequested)
        {
            // Taken before the configuration is read, so that no change is missed.
            var change = getNextChange();
            var delay = await UpdateAsync(runner, () => change.IsCompleted, cancellationToken).ConfigureAwait(false);
            await change.WaitAsync(delay, timeProvider, cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    /// <summary>
    /// Shows the history that the control has begun or ended, if it records already.
    /// </summary>
    public void RecordControl()
    {
        if (manager.IsControlling is not null)
        {
            RecordedControl.Record(manager);
        }
    }

    // Returns the time until the next update.
    private async Task<TimeSpan> UpdateAsync(SimulationRunner runner, Func<bool> isOutdated, CancellationToken cancellationToken)
    {
        try
        {
            var now = timeProvider.GetUtcNow();
            _recordedControl.Update(GetHistoryStores(), now);
            var paths = new RecordedPaths(pathResolver, manager);
            var setup = new SimulationSetupBuilder(manager, paths, timeProvider.LocalTimeZone).Build(now);
            if (paths.Missing.Count > 0)
            {
                ReportMissingPaths(paths.Missing, now);
                return WaitingInterval;
            }

            _missingSince = null;
            if (setup.Start > now)
            {
                runner.Reset();
                ResultsPublisher.Clear(manager);
                SetStatus(ServiceStatus.Running, StatusMessages.GetLaterStart(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(setup.Start, timeProvider.LocalTimeZone).DateTime)));
                return UpdateInterval;
            }

            return await SimulateAsync(runner, setup, paths, now, isOutdated, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return TimeSpan.Zero;
        }
        catch (EnergyConfigurationException exception)
        {
            ReportInvalidConfiguration(exception.Message);
        }
        catch (Exception exception)
        {
            // It is tried again every minute, so the same error would fill the log.
            if (SetStatus(ServiceStatus.Error, exception.Message))
            {
                logger.LogError(exception, "The energy manager {Title} could not update its simulation.", manager.GetTitle());
            }
        }

        return UpdateInterval;
    }

    private async Task<TimeSpan> SimulateAsync(
        SimulationRunner runner,
        SimulationSetup setup,
        RecordedPaths paths,
        DateTimeOffset now,
        Func<bool> isOutdated,
        CancellationToken cancellationToken)
    {
        // The first minutes of a store in memory would look like a finished result.
        if (!runner.HasResults && now - _startedAt < MaximumOpeningTime && IsAStoreOpening())
        {
            ReportWaiting();
            return WaitingInterval;
        }

        var update = await runner.UpdateAsync(setup, now, ReportProgress, isOutdated, cancellationToken).ConfigureAwait(false);
        if (update is not null)
        {
            ResultsPublisher.Publish(manager, update);
            _missingValuesMessage = MissingValuesMessage.Create(
                update.Results.CoveredShare, runner.GetMissingShares().Select(value => (paths.GetEntry(value.Path), value.Path, value.Share)));
            await EndedSelections.RemoveAsync(manager.Loads, update.Results.Sessions, cancellationToken).ConfigureAwait(false);
        }
        else if (isOutdated())
        {
            return TimeSpan.Zero;
        }
        else if (!runner.HasResults)
        {
            ReportWaiting();
            return WaitingInterval;
        }

        ResultsPublisher.PublishVehicles(manager);
        var messages = new[] { _missingValuesMessage, _missingRecipients.Get(now) }.OfType<string>().ToArray();
        SetStatus(ServiceStatus.Running, messages.Length > 0 ? string.Join(" ", messages) : null);
        return UpdateInterval;
    }

    private IEnumerable<IHistoryStore> GetHistoryStores() =>
        ((IInterceptorSubject)manager).Context.TryGetService<ISubjectRegistry>()?.KnownSubjects.Keys.OfType<IHistoryStore>() ?? [];

    private bool IsAStoreOpening() =>
        GetHistoryStores().Any(store => store.IsRecording && store.CoverageRanges.IsEmpty);

    private void ReportWaiting()
    {
        // The results of another configuration must not look like those of this one.
        ResultsPublisher.Clear(manager);
        SetStatus(ServiceStatus.Starting, StatusMessages.WaitingForValues);
    }

    private void ReportInvalidConfiguration(string message)
    {
        if (SetStatus(ServiceStatus.Error, message))
        {
            logger.LogWarning("The configuration of the energy manager {Title} is invalid: {Message}", manager.GetTitle(), message);
        }
    }

    // Devices can still be loading after a start, so a missing path is no error at once.
    private void ReportMissingPaths(IReadOnlyCollection<(string Path, string Problem, bool IsFound)> missing, DateTimeOffset now)
    {
        _missingSince ??= now;
        var isError = now - _missingSince >= MaximumWaitingTime;
        var notFound = missing.Where(entry => !entry.IsFound).Select(entry => entry.Path).ToArray();
        var waiting = notFound.Length > 0 ? $"Waiting for '{string.Join("', '", notFound)}'." : StatusMessages.WaitingForValues;
        var message = isError
            ? $"{string.Join(" ", missing.Select(entry => entry.Problem))} Correct the path, or check why the device is not loaded."
            : waiting;
        if (SetStatus(isError ? ServiceStatus.Error : ServiceStatus.Starting, message) && isError)
        {
            logger.LogWarning("The energy manager {Title} does not find its devices: {Message}", manager.GetTitle(), message);
        }
    }

    private void ReportProgress(decimal progress)
    {
        manager.Progress = progress;
        if (progress < 1m)
        {
            SetStatus(ServiceStatus.Running, "Simulating the recorded days.");
        }
    }

    // Returns whether something changed.
    private bool SetStatus(ServiceStatus status, string? message)
    {
        var isChanged = manager.Status != status || manager.StatusMessage != message;
        manager.Status = status;
        manager.StatusMessage = message;
        return isChanged;
    }
}
