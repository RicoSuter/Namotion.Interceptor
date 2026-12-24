namespace HomeBlaze.Energy.Control;

/// <summary>
/// Something that has happened while an energy manager controls loads. Each one is reported once when it begins.
/// </summary>
/// <param name="Kind">What has happened.</param>
/// <param name="LoadName">The name of the load in <see cref="EnergyManager.Loads"/>, or null for the whole manager.</param>
/// <param name="Time">When it was noticed.</param>
/// <param name="Message">The details for the user, or null.</param>
internal sealed record ControlEvent(ControlEventKind Kind, string? LoadName, DateTimeOffset Time, string? Message);
