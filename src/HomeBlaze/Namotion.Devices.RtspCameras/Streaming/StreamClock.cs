namespace Namotion.Devices.RtspCameras.Streaming;

/// <summary>
/// Turns the RTP timestamps of a camera into times that increase with every picture. The timestamps have 32 bits, count
/// 90000 per second and start anywhere with each connection.
/// </summary>
internal sealed class StreamClock(TimeProvider timeProvider)
{
    private const int UnitsPerSecond = 90000;
    private const int MaximumStep = 10 * UnitsPerSecond; // A connection without a packet ends after 10 seconds
    private const int MaximumStepBack = UnitsPerSecond; // More than pictures that are not in the order of their times

    private uint? _timestamp;
    private long _updatedAt = timeProvider.GetTimestamp();
    private long _cameraTime;
    private long _time;

    /// <summary>Call this for a new connection, before its first timestamp.</summary>
    public void Restart() => _timestamp = null;

    public TimeSpan GetTime(uint timestamp)
    {
        var step = timestamp - _timestamp is { } difference ? (int)difference : int.MaxValue;
        if (step is >= -MaximumStepBack and <= MaximumStep)
        {
            _cameraTime += step;
        }
        else
        {
            // Another connection, or a camera that corrected its clock: the time that has passed here is the best guess.
            _cameraTime = _time + (long)(timeProvider.GetElapsedTime(_updatedAt).TotalSeconds * UnitsPerSecond);
        }

        _timestamp = timestamp;
        _updatedAt = timeProvider.GetTimestamp();

        // A timestamp that goes back a little is only corrected, so that the times stay close to those of the camera.
        _time = Math.Max(_time + 1, _cameraTime);

        // Ticks per second divided by units per second, reduced, because the unreduced product overflows after 118 days.
        return TimeSpan.FromTicks(_time * 1000 / 9);
    }
}
