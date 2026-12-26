namespace HomeBlaze.Virtual.Runtime;

/// <summary>
/// Runs an update that computes a value from state and writes it, such as a status message, so that the last write
/// agrees with the last state when several threads ask for it at the same time.
/// </summary>
/// <param name="update">Reads the state and writes the value; may run on several threads at once.</param>
internal sealed class StatusUpdater(Action update)
{
    private int _version;

    /// <summary>
    /// Runs the update, and again for as long as another call came in while it ran. Holds no lock, as the update writes
    /// tracked properties whose observers run inline.
    /// </summary>
    public void Invoke()
    {
        Interlocked.Increment(ref _version);
        int version;
        do
        {
            version = Volatile.Read(ref _version);
            update();
        }
        while (version != Volatile.Read(ref _version));
    }
}
