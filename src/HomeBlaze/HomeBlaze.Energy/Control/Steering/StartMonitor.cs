namespace HomeBlaze.Energy.Control.Steering;

/// <summary>
/// Notices a device that does not draw power after it was switched on again, as some cars do after a pause.
/// </summary>
/// <remarks>
/// Only a device that the manager has switched off before counts. One that drew nothing then is not switched off at all, so a car that is full is no failure.
/// </remarks>
/// <param name="timeProvider">The clock.</param>
internal sealed class StartMonitor(TimeProvider timeProvider)
{
    private static readonly TimeSpan ResumeTimeout = TimeSpan.FromMinutes(5);

    private bool _wasSwitchedOff;
    private long? _waitingSince;

    /// <summary>
    /// Whether the device did not start in this session.
    /// </summary>
    public bool DidNotStart { get; private set; }

    /// <summary>
    /// Takes the next reading.
    /// </summary>
    /// <param name="isSwitchedOff">Whether the manager still holds the device off, also while the start waits for something.</param>
    /// <param name="isAsked">Whether power is asked of the device and the installation has power left for it.</param>
    /// <param name="power">The power in W after the last command, or null when it is not known.</param>
    /// <param name="idlePower">The most in W that the device draws while it does nothing.</param>
    public void Follow(bool isSwitchedOff, bool isAsked, decimal? power, decimal idlePower)
    {
        if (isSwitchedOff)
        {
            (_wasSwitchedOff, _waitingSince) = (true, null);
        }
        else if (!isAsked || power > idlePower)
        {
            _wasSwitchedOff &= !isAsked;
            _waitingSince = null;
        }
        else if (_wasSwitchedOff)
        {
            _waitingSince ??= timeProvider.GetTimestamp();
            DidNotStart |= power is not null && timeProvider.GetElapsedTime(_waitingSince.Value) >= ResumeTimeout;
        }
    }

    /// <summary>
    /// Starts again for the next session.
    /// </summary>
    public void Reset() => (DidNotStart, _wasSwitchedOff, _waitingSince) = (false, false, null);
}
