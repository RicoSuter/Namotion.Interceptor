namespace HomeBlaze.Energy.Blazor.Timelines.Stretches;

/// <summary>What a plugged in car does during a <see cref="TimelineStretch"/>.</summary>
public enum StretchKind
{
    /// <summary>It charges.</summary>
    Charging,

    /// <summary>It does not charge, although it is not known to be full.</summary>
    Waiting,

    /// <summary>It has all its energy. In reality this is only very likely, because it stopped by itself.</summary>
    Full
}
