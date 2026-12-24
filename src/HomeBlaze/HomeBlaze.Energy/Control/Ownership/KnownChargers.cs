using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Control.Ownership;

/// <summary>
/// The chargers whose serial numbers are known, as one of them sees the others.
/// </summary>
/// <param name="finder">Finds the devices.</param>
/// <param name="store">The saved data.</param>
/// <param name="key">The key of the charger that asks.</param>
internal sealed class KnownChargers(DeviceFinder finder, ControlStore store, string key)
{
    /// <summary>
    /// Finds the other chargers that cannot be found now. One whose number was never known for long enough can be the mistyped one itself, so it does not count.
    /// </summary>
    public IEnumerable<SavedCharger> FindMissing() => Others.Where(charger => charger.WaitingSince is null && !finder.IsFound(charger));

    /// <summary>
    /// Forgets the chargers that became known only while this one was away and others were at its place, and that are gone again. Their numbers were most
    /// likely mistyped, and must not count as known when that happens again.
    /// </summary>
    /// <param name="path">The canonical path of this charger.</param>
    /// <param name="followedAt">When this charger was followed last before it was away, at most some minutes too early.</param>
    /// <exception cref="IOException">A file cannot be deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">A file cannot be deleted.</exception>
    public void ForgetReplacements(string path, DateTimeOffset followedAt)
    {
        // The time alone is not enough, because it is only saved every few minutes: after a crash, a charger that was known all the time can look newer.
        foreach (var charger in Others.Where(charger => charger.IsReplacement && charger.KnownSince > followedAt))
        {
            if (DeviceIdentity.IsSamePath(charger.DevicePath, path) && finder.FindPath(charger) is null)
            {
                store.DeleteCharger(charger.Key);
            }
        }
    }

    private IEnumerable<SavedCharger> Others =>
        store.Chargers.Where(charger => charger.SerialNumber is not null && !DeviceIdentity.IsSamePath(charger.Key, key));
}
