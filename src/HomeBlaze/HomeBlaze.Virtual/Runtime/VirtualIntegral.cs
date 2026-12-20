using System.Diagnostics.CodeAnalysis;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>
/// The sum of a value over time, in value times hours, so that watts add up to watt hours. It counts from its start but
/// has no value before it is restored. Thread-safe.
/// </summary>
internal sealed class VirtualIntegral(TimeProvider timeProvider)
{
    // Advanced at least every ten seconds while the process runs, so a longer pause is one in which it was suspended or
    // hung, and the value that was held then is not known to have lasted.
    private static readonly TimeSpan LongestCountedPause = TimeSpan.FromSeconds(30);

    private readonly Lock _lock = new();
    private double _sum;
    private double? _heldValue;
    private long _heldSince;
    private bool _isRestored;

    // A decimal is not written atomically, so the value is boxed for the getters, which read it without the lock.
    private volatile object? _published;

    /// <summary>The sum as it was published last; null before it is restored and published.</summary>
    public decimal? Value => (decimal?)_published;

    /// <summary>Whether the sum continues from a restored one already.</summary>
    public bool IsRestored
    {
        get
        {
            lock (_lock)
            {
                return _isRestored;
            }
        }
    }

    /// <summary>Begins anew with the value, without a sum, until <see cref="Restore"/>.</summary>
    public void Start(decimal? value)
    {
        lock (_lock)
        {
            _sum = 0;
            _isRestored = false;
            _published = null;
            Hold(value, timeProvider.GetTimestamp());
        }
    }

    /// <summary>Adds the value held since the last call times the time it lasted, and holds the given one from now on.</summary>
    public void Advance(decimal? value)
    {
        lock (_lock)
        {
            // Read once: the next stretch has to begin where this one ends.
            var now = timeProvider.GetTimestamp();
            var elapsed = timeProvider.GetElapsedTime(_heldSince, now);
            if (_heldValue is { } heldValue && elapsed <= LongestCountedPause)
            {
                _sum += heldValue * elapsed.TotalHours;
            }

            Hold(value, now);
        }
    }

    /// <summary>Adds what was counted since the start to the given sum, or to 0 without one.</summary>
    public void Restore(double? sum)
    {
        lock (_lock)
        {
            _sum += sum ?? 0;
            _isRestored = true;
        }
    }

    /// <summary>
    /// Takes the sum over into <see cref="Value"/>; returns whether that changed it. Does nothing before
    /// <see cref="Restore"/> and for a sum that a decimal cannot hold.
    /// </summary>
    public bool Publish()
    {
        lock (_lock)
        {
            if (!_isRestored || !TryGetDecimal(_sum, out var sum) || sum == Value)
            {
                return false;
            }

            _published = sum;
            return true;
        }
    }

    private void Hold(decimal? value, long since)
    {
        _heldValue = (double?)value;
        _heldSince = since;
    }

    private static bool TryGetDecimal(double value, [NotNullWhen(true)] out decimal? result)
    {
        // The largest decimal rounds up as a double, which then is beyond the range.
        result = Math.Abs(value) < (double)decimal.MaxValue ? (decimal)value : null;
        return result is not null;
    }
}
