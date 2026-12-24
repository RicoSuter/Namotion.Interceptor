using HomeBlaze.Abstractions;
using HomeBlaze.History;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Samples.Simulation;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Samples.History;

/// <summary>
/// What a simulated house uses of the history of its installation.
/// </summary>
/// <param name="house">The house.</param>
/// <param name="timeProvider">The clock with the time zone of the house.</param>
internal sealed class HouseHistory(SimulatedHouse house, TimeProvider timeProvider)
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan MaximumWaitingTime = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Waits until all stores have opened and the house has its path, at most 30 seconds.
    /// </summary>
    public async Task WaitUntilOpenAsync(CancellationToken cancellationToken)
    {
        var start = timeProvider.GetUtcNow();
        while (!IsOpen() && timeProvider.GetUtcNow() - start < MaximumWaitingTime)
        {
            await Task.Delay(CheckInterval, timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Creates the sample history for the time before the recording began.
    /// </summary>
    /// <param name="model">The house that lives in this time.</param>
    /// <param name="devices">The devices to create the values of.</param>
    /// <param name="period">The time to fill.</param>
    /// <exception cref="InvalidOperationException">The house has no path.</exception>
    public SampleHistoryStore CreateSampleHistory(HouseModel model, HouseDevices devices, SampleHistoryPeriod period)
    {
        if (GetResolver() is not { } resolver || GetPath() is not { } path)
        {
            throw CreateMissingPathException();
        }

        var (samples, paths) = new SampleHistoryWriter(devices, resolver).Write(model, period, path);
        return new SampleHistoryStore(samples, paths, GetPath);
    }

    /// <summary>
    /// Finds the time of a sample history.
    /// </summary>
    /// <exception cref="InvalidOperationException">There is no room for samples, or it is not known yet whether there is. The message says why.</exception>
    public SampleHistoryPeriod FindSamplePeriod()
    {
        if (GetPath() is null)
        {
            throw CreateMissingPathException();
        }

        if (GetStores().OfType<SampleHistoryStore>().Any(store => store != house.SampleHistory))
        {
            throw new InvalidOperationException("There is no sample history, because another simulated house has one.");
        }

        var coverages = GetRecordingStores().Select(store => store.CoverageRanges).ToArray();
        if (Array.Exists(coverages, coverage => coverage.IsEmpty))
        {
            // Its values could lie in the time of the samples.
            throw new InvalidOperationException("There is no sample history, because a history store has not opened yet. Create it once all stores have opened.");
        }

        return SampleHistoryPeriod.Find(coverages.SelectMany(coverage => coverage), timeProvider.GetUtcNow(), timeProvider.LocalTimeZone)
            ?? throw new InvalidOperationException(
                $"There is no sample history, because history has already recorded the last {SampleHistoryPeriod.RecentDays} days.");
    }

    private bool IsOpen()
    {
        var stores = GetRecordingStores().ToArray();
        return stores.Length > 0 && Array.TrueForAll(stores, store => !store.CoverageRanges.IsEmpty) && GetPath() is not null;
    }

    private ISubjectPathResolver? GetResolver() => ((IInterceptorSubject)house).Context.TryGetService<ISubjectPathResolver>();

    private string? GetPath() => GetResolver()?.GetPath(house, PathStyle.Canonical);

    // One that is disabled or could not open never opens, and nobody sees its values.
    private IEnumerable<IHistoryStore> GetRecordingStores() => GetStores().Where(store => store.IsRecording);

    private IEnumerable<IHistoryStore> GetStores() =>
        ((IInterceptorSubject)house).Context.TryGetService<ISubjectRegistry>()?.KnownSubjects.Keys.OfType<IHistoryStore>() ?? [];

    private static InvalidOperationException CreateMissingPathException() =>
        new("There is no sample history, because the house has no path yet.");
}
