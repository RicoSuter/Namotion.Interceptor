namespace HomeBlaze.Energy.Control.Saving;

/// <summary>
/// What is known about one device while a manager owns it, and its file as long as something must be undone. Thread-safe.
/// </summary>
/// <param name="store">The store with the file.</param>
/// <param name="saved">What is saved now, or an empty record of the device.</param>
internal sealed class DeviceMemory(ControlStore store, SavedLoad saved)
{
    private readonly Lock _lock = new();
    private volatile SavedLoad _current = saved;

    /// <summary>
    /// The last value that was saved, or that needs no file because nothing must be undone.
    /// </summary>
    public SavedLoad Current => _current;

    /// <summary>
    /// Changes the value and its file. The last value stays when the file cannot be written.
    /// </summary>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be written.</exception>
    public void Update(Func<SavedLoad, SavedLoad> change)
    {
        lock (_lock)
        {
            var next = change(_current);
            if (next != _current)
            {
                if (next.HasChanges || _current.HasChanges)
                {
                    store.Save(next);
                }

                _current = next;
            }
        }
    }
}
