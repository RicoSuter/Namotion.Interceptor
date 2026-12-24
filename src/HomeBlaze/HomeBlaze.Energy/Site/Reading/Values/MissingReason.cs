namespace HomeBlaze.Energy.Site.Reading.Values;

/// <summary>
/// Why a value of a device is not known.
/// </summary>
internal enum MissingReason
{
    /// <summary>The path leads to no property, or to one that cannot have the value.</summary>
    NotFound,

    /// <summary>The device reports that it is not connected.</summary>
    Offline,

    /// <summary>The device is connected and reports no value.</summary>
    Empty,

    /// <summary>The device has been silent for longer than <see cref="LiveValue.StaleTimeout"/>.</summary>
    Outdated
}
