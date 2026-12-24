namespace HomeBlaze.Energy.Results.Accumulation;

/// <summary>
/// What a simulation compares. The value is the index in the arrays with one element per variant.
/// </summary>
internal enum SimulationVariant
{
    /// <summary>The recorded values, without any model.</summary>
    Real,

    /// <summary>The virtual house in which every car charges at once.</summary>
    WithoutManager,

    /// <summary>The virtual house with the energy manager, whose cars follow the recording while the real manager was active.</summary>
    WithManager
}
