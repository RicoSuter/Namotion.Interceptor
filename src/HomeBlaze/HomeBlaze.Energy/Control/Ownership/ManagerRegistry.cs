using System.Runtime.CompilerServices;
using HomeBlaze.Energy.Control.Saving;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Services;

namespace HomeBlaze.Energy.Control.Ownership;

/// <summary>
/// Which energy manager of a graph owns which device and meter, and what is saved about the devices. A device stays with its owner until it was given back,
/// so that two managers never send commands to the same one. Thread-safe.
/// </summary>
internal sealed class ManagerRegistry
{
    private static readonly ConditionalWeakTable<SubjectPathResolver, ManagerRegistry> Registries = [];

    private readonly Lock _lock = new();

    private readonly Dictionary<string, ControlOwner> _owners = new(DeviceIdentity.PathComparer);
    private readonly Dictionary<string, long> _abandonedSince = new(DeviceIdentity.PathComparer);
    private ControlStore? _store;

    /// <summary>
    /// Occurs after an owner has stopped, which can leave devices that another manager must give back.
    /// </summary>
    public event Action? OwnerStopped;

    /// <summary>
    /// Replaces a file of the store as a whole, null for the default. Tests of many days do not wait for the disk.
    /// </summary>
    public Action<string, byte[]>? WriteFile { get; init; }

    /// <summary>
    /// Ends the control of all managers before the host stops their devices.
    /// </summary>
    public ControlShutdown Shutdown { get; } = new();

    /// <summary>
    /// Gets the registry of a graph.
    /// </summary>
    public static ManagerRegistry Get(SubjectPathResolver resolver) => Registries.GetValue(resolver, _ => new ManagerRegistry());

    /// <summary>
    /// Gets the store of the graph. Reads the files when it is called for the first time.
    /// </summary>
    /// <exception cref="IOException">A file cannot be read. The next call tries it again.</exception>
    /// <exception cref="UnauthorizedAccessException">A file cannot be read. The next call tries it again.</exception>
    public ControlStore GetStore(string dataDirectory)
    {
        lock (_lock)
        {
            return _store ??= new ControlStore(dataDirectory, WriteFile);
        }
    }

    /// <summary>
    /// Makes an owner the one of all paths, or of none of them when another one owns at least one.
    /// </summary>
    /// <param name="owner">The owner, which can already own some of them.</param>
    /// <param name="paths">The canonical paths of devices and meters.</param>
    /// <returns>The first path that another one owns, or null.</returns>
    public ClaimConflict? TryClaim(ControlOwner owner, IReadOnlyCollection<string> paths)
    {
        lock (_lock)
        {
            foreach (var path in paths)
            {
                if (_owners.TryGetValue(path, out var other) && other != owner)
                {
                    return new ClaimConflict(path, other);
                }
            }

            foreach (var path in paths)
            {
                _owners[path] = owner;
                _abandonedSince.Remove(path);
            }

            return null;
        }
    }

    /// <summary>
    /// Releases what an owner has, except some paths.
    /// </summary>
    public void ReleaseExcept(ControlOwner owner, IReadOnlySet<string> keptPaths)
    {
        lock (_lock)
        {
            foreach (var path in _owners.Where(entry => entry.Value == owner && !keptPaths.Contains(entry.Key)).Select(entry => entry.Key).ToArray())
            {
                _owners.Remove(path);
            }
        }
    }

    /// <summary>
    /// Releases everything that an owner has, because it stops.
    /// </summary>
    public void Stop(ControlOwner owner)
    {
        ReleaseExcept(owner, new HashSet<string>());
        OwnerStopped?.Invoke();
    }

    /// <summary>
    /// Gets how long a device has had neither an owner nor the manager that has steered it last. Zero when it has one of them or is asked for the first time.
    /// </summary>
    /// <param name="path">The canonical path of the device.</param>
    /// <param name="isManagerGone">Whether that manager does not exist now.</param>
    /// <param name="timeProvider">The clock.</param>
    public TimeSpan GetAbandonedTime(string path, bool isManagerGone, TimeProvider timeProvider)
    {
        lock (_lock)
        {
            if (!isManagerGone || _owners.ContainsKey(path))
            {
                _abandonedSince.Remove(path);
                return TimeSpan.Zero;
            }

            if (!_abandonedSince.TryGetValue(path, out var since))
            {
                _abandonedSince[path] = since = timeProvider.GetTimestamp();
            }

            return timeProvider.GetElapsedTime(since);
        }
    }
}
