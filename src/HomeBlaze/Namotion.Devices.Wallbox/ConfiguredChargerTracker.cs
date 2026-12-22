namespace Namotion.Devices.Wallbox;

/// <summary>
/// Tracks the configured charger, whose generation counts the changes of the serial number, and the charger that the shown values come from.
/// A result carries the configured charger that it was requested for, and is dropped when the number has changed since. A command is sent only
/// to the configured charger, and only once it has answered.
/// </summary>
internal sealed class ConfiguredChargerTracker(StateWriteQueue stateWrites)
{
    // Guards the changes of the configured charger, and nothing else is called while it is held.
    private readonly Lock _lock = new();

    // Read instead of SerialNumber, which takes the lock of the subject that a caller can hold while it waits for a command.
    private volatile ConfiguredCharger _configured = new(0, string.Empty);

    // Null without a status. Written by the state writes only.
    private volatile ConfiguredCharger? _answered;

    /// <summary>
    /// Gets the charger that the requests are for.
    /// </summary>
    public ConfiguredCharger Configured => _configured;

    /// <summary>
    /// Gets the charger that the shown values come from, or <c>null</c> without a status.
    /// </summary>
    public ConfiguredCharger? Answered => _answered;

    /// <summary>
    /// Counts the generation up before a new serial number is stored, so that a command started during the write is refused until the new charger
    /// answers. The number stays, because the write can still be rejected: the next status of that number is then answered again.
    /// </summary>
    public void CountUpBeforeSerialNumberChange()
    {
        lock (_lock)
        {
            _configured = _configured with { Generation = _configured.Generation + 1 };
        }
    }

    /// <summary>
    /// Configures the stored serial number with a new generation, unless it is configured already.
    /// </summary>
    /// <param name="storedSerialNumber">The field that stores the serial number.</param>
    /// <returns>The newly configured charger, or <c>null</c> when the number was configured already.</returns>
    public ConfiguredCharger? PublishSerialNumber(ref string storedSerialNumber)
    {
        // Each write calls this on its own thread after its own store, so the call that runs last under the lock reads the number that was stored
        // last, and the calls of earlier stores then find it configured and return. This holds also without a context, whose writes take no lock.
        lock (_lock)
        {
            var serialNumber = Volatile.Read(ref storedSerialNumber);

            // A poll or another change has published the number already, and the new charger can have answered since.
            if (_configured.SerialNumber == serialNumber)
            {
                return null;
            }

            var charger = new ConfiguredCharger(_configured.Generation + 1, serialNumber);
            _configured = charger;
            return charger;
        }
    }

    /// <summary>
    /// Records, as a state write, that the shown values come from the charger, unless the serial number has changed since it was requested.
    /// </summary>
    /// <returns><c>false</c> when the serial number has changed and nothing was recorded.</returns>
    public bool TrySetAnswered(ConfiguredCharger charger)
    {
        stateWrites.ThrowIfNotDraining();
        if (charger.Generation != _configured.Generation)
        {
            return false;
        }

        _answered = charger;
        return true;
    }

    /// <summary>
    /// Gets, as a state write, whether the shown values come from a charger that was configured before the given generation.
    /// </summary>
    public bool HasAnsweredBefore(long generation)
    {
        stateWrites.ThrowIfNotDraining();
        return _answered is { } charger && charger.Generation < generation;
    }

    /// <summary>
    /// Records, as a state write, that no value is shown.
    /// </summary>
    public void ClearAnswered()
    {
        stateWrites.ThrowIfNotDraining();
        _answered = null;
    }

    /// <summary>
    /// Throws an <see cref="InvalidOperationException"/> unless the charger is the configured one and has answered.
    /// </summary>
    /// <param name="charger">The charger that the command was decided for.</param>
    /// <param name="storedSerialNumber">The stored serial number, which the thread of the caller passes.</param>
    public void ThrowIfNotAnswered(ConfiguredCharger charger, string? storedSerialNumber = null)
    {
        // The charger is also compared with the configured one, because the write that clears the answered charger after a change of the serial
        // number can still be queued. The stored number is compared as well: a write of the number that failed after the number was stored has
        // not published it, and the former charger can have answered for the generation that was counted up before the store.
        var configured = _configured;
        if (charger.SerialNumber != configured.SerialNumber)
        {
            ThrowForAnotherCharger(charger);
        }

        if (charger != configured || _answered != charger)
        {
            throw new InvalidOperationException($"The command was not sent, because the charger {charger.SerialNumber} has not answered yet.");
        }

        if (storedSerialNumber is not null && charger.SerialNumber != storedSerialNumber)
        {
            ThrowForAnotherCharger(charger);
        }
    }

    private static void ThrowForAnotherCharger(ConfiguredCharger charger)
    {
        throw new InvalidOperationException($"The command was not sent, because it was for the charger {charger.SerialNumber} and another one is configured now.");
    }
}
