using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Control.Steering;

/// <summary>
/// Decides whether a load is left to its owner, because somebody else has switched it off.
/// </summary>
internal sealed class ExternalChangeDetector
{
    private DateTimeOffset? _seenAt;
    private FlexibleLoadMode? _mode;

    // The owner has changed the mode although the load was switched off, so this is over for him.
    private bool _isIgnored;

    /// <summary>
    /// Whether the load is left to its owner.
    /// </summary>
    public bool IsLeftToOwner { get; private set; }

    /// <summary>
    /// Whether one reading shows that somebody else has switched off the load, so that it must not be switched on before the next one.
    /// </summary>
    public bool IsUncertain { get; private set; }

    /// <summary>
    /// Takes the next reading.
    /// </summary>
    /// <param name="setting">The setting of the load.</param>
    /// <param name="mode">The mode of the load. In mode Off or Normal, it does not matter who has switched it off.</param>
    /// <param name="isReady">Whether the load is ready.</param>
    /// <param name="isSwitchedOff">Whether the reading shows that somebody else has switched off the load.</param>
    /// <param name="readAt">When the device was asked, or null when it is not known now.</param>
    public void Follow(ExternalChange setting, FlexibleLoadMode mode, bool isReady, bool isSwitchedOff, DateTimeOffset? readAt)
    {
        FollowMode(mode, isSwitchedOff);
        var isRespected = IsRespected(setting, mode);
        if (!isRespected || (!isReady && setting == ExternalChange.RespectUntilNotReady))
        {
            Forget();
        }

        if (!isReady || !isSwitchedOff)
        {
            _isIgnored = false;
            (IsUncertain, _seenAt) = (false, null);
        }
        else if (isRespected && !_isIgnored && !IsLeftToOwner)
        {
            // An old state that a cloud shows once more must not look like a decision of the owner.
            IsLeftToOwner = readAt > _seenAt;
            IsUncertain = !IsLeftToOwner;
            _seenAt ??= readAt;
        }
    }

    private static bool IsRespected(ExternalChange setting, FlexibleLoadMode mode) =>
        setting != ExternalChange.Override && mode is not (FlexibleLoadMode.Off or FlexibleLoadMode.Normal);

    // Only a new mode of the owner, and not the first one that is seen.
    private void FollowMode(FlexibleLoadMode mode, bool isSwitchedOff)
    {
        if (mode != _mode)
        {
            _isIgnored = _mode is not null && isSwitchedOff;
            _mode = mode;
            Forget();
        }
    }

    private void Forget() => (IsLeftToOwner, IsUncertain, _seenAt) = (false, false, null);
}
