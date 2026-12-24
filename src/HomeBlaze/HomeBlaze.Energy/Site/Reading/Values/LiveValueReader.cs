using System.Globalization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Site.Reading.Values;

/// <summary>
/// Reads values of devices in the graph and decides whether they still count.
/// </summary>
/// <remarks>
/// A value that stays the same is not written again, so its device must tell when it was last updated, see <see cref="ReportTimes"/>. Otherwise a value
/// that stays the same counts as silent. One read at a time, it is not thread-safe.
/// </remarks>
/// <param name="resolver">Resolves the paths in the graph.</param>
/// <param name="origin">The subject that relative paths start at.</param>
/// <param name="timeProvider">The clock.</param>
internal sealed class LiveValueReader(SubjectPathResolver resolver, IInterceptorSubject origin, TimeProvider timeProvider)
{
    // Beyond what decimal holds, and no power or level.
    private const double MaximumNumber = 1e15;

    // When the latest report of each value was first seen here. A report of a clock that is ahead, or from before the clock was set back, would otherwise
    // never get old.
    private readonly Dictionary<string, Sighting> _sightings = new(StringComparer.Ordinal);

    /// <summary>
    /// Reads the property that a path leads to.
    /// </summary>
    /// <param name="path">The configured path.</param>
    /// <param name="unit">The unit of the value, <see cref="StateUnit.Watt"/> or <see cref="StateUnit.Percent"/>.</param>
    public LiveValue Read(string path, StateUnit unit) =>
        resolver.ResolveDisplayablePropertyFrom(path, PathStyle.Canonical, origin) is { } property
            ? Read(path, property, unit, LiveValue.StaleTimeout)
            : LiveValue.Missing(MissingReason.NotFound, "was not found");

    /// <summary>
    /// Reads a property.
    /// </summary>
    /// <param name="path">The configured path that leads to the property or its device. Each value has its own.</param>
    /// <param name="property">The property.</param>
    /// <param name="unit">The unit of the value, <see cref="StateUnit.Watt"/> or <see cref="StateUnit.Percent"/>.</param>
    /// <param name="timeout">How long the device can be silent.</param>
    public LiveValue Read(string path, RegisteredSubjectProperty property, StateUnit unit, TimeSpan timeout)
    {
        if (PropertyCheck.FindProblem(property, unit) is { } problem)
        {
            return LiveValue.Missing(MissingReason.NotFound, problem);
        }

        // Before the value, so that the value is never older than its time.
        var times = ReportTimes.Get(property.Reference);
        if (times.IsOffline)
        {
            return LiveValue.Missing(MissingReason.Offline, "is offline") with { LastValue = GetNumber(property.GetValue()) };
        }

        if (GetNumber(property.GetValue()) is not { } value)
        {
            var missingProblem = unit == StateUnit.Percent ? "reports no level" : "reports no power";
            return LiveValue.Missing(MissingReason.Empty, missingProblem) with { WrittenAt = times.WrittenAt };
        }

        var now = timeProvider.GetUtcNow();
        var sighting = See(path, times.ReportedAt ?? DateTimeOffset.MinValue, now);
        if (now - sighting.ReportedAt > timeout || timeProvider.GetElapsedTime(sighting.Timestamp) > timeout)
        {
            return LiveValue.Missing(MissingReason.Outdated, DescribeSilence(times, sighting, timeout)) with { LastValue = value, WrittenAt = times.WrittenAt };
        }

        var confirmedAt = GetEarlier(sighting.ReportedAt, sighting.SeenAt);
        return new LiveValue { Value = value, LastValue = value, ConfirmedAt = confirmedAt, ReadAt = GetEarlier(times.ReadAt!.Value, confirmedAt), WrittenAt = times.WrittenAt };
    }

    private Sighting See(string path, DateTimeOffset reportedAt, DateTimeOffset now)
    {
        var isKnown = _sightings.TryGetValue(path, out var sighting);
        if (!isKnown || sighting!.ReportedAt != reportedAt)
        {
            _sightings[path] = sighting = new Sighting(reportedAt, now, timeProvider.GetTimestamp(), IsFirst: !isKnown);
        }

        return sighting;
    }

    private string DescribeSilence(ReportTimes times, Sighting sighting, TimeSpan timeout)
    {
        var minutes = string.Create(CultureInfo.InvariantCulture, $"{timeout.TotalMinutes:0.#} minutes");
        var wasOldWhenSeen = sighting.SeenAt - sighting.ReportedAt > timeout;
        if (!sighting.IsFirst && wasOldWhenSeen && timeProvider.GetElapsedTime(sighting.Timestamp) <= timeout)
        {
            return $"is reported with times that are more than {minutes} old, so the clock of its device seems to be behind";
        }

        return times.HasDeviceTime
            ? $"has reported nothing for more than {minutes}"
            : $"has not changed for more than {minutes}, and its device does not say when it was last read";
    }

    private static DateTimeOffset GetEarlier(DateTimeOffset first, DateTimeOffset second) => first < second ? first : second;

    private static decimal? GetNumber(object? value) => value switch
    {
        null => null,
        double number => Math.Abs(number) < MaximumNumber ? (decimal)number : null,
        float number => Math.Abs(number) < MaximumNumber ? (decimal)number : null,
        _ => Convert.ToDecimal(value, CultureInfo.InvariantCulture)
    };

    private sealed record Sighting(DateTimeOffset ReportedAt, DateTimeOffset SeenAt, long Timestamp, bool IsFirst);
}
