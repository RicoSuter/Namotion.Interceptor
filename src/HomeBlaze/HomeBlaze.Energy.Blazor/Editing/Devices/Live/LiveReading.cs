namespace HomeBlaze.Energy.Blazor.Editing.Devices.Live;

/// <summary>The last number that a device has reported, and whether it still says what happens now.</summary>
/// <param name="Value">The number, or null when there is none.</param>
/// <param name="OutdatedAge">How long ago the device reported it, when that is longer than normal. Otherwise null.</param>
/// <param name="IsConnected">Whether neither the device nor one that it belongs to reports that it is not connected.</param>
internal sealed record LiveReading(decimal? Value, TimeSpan? OutdatedAge, bool IsConnected)
{
    /// <summary>
    /// Whether the number is the one of now. An old power at which nothing flows counts as well, because a solar value is 0 the whole night and nobody
    /// reports an unchanged value again.
    /// </summary>
    public bool IsPresent => IsConnected && Value is { } value && (OutdatedAge is null || Math.Abs(value) <= DirectionReading.IdlePower);
}
