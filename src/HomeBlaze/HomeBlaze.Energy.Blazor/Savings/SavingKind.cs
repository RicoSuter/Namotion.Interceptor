namespace HomeBlaze.Energy.Blazor.Savings;

/// <summary>What the results say about the energy manager.</summary>
internal enum SavingKind
{
    /// <summary>The saving is so small that it says nothing, also when it is slightly negative.</summary>
    AboutZero,

    /// <summary>The house would cost less with the energy manager.</summary>
    Saves,

    /// <summary>The house would cost more with the energy manager.</summary>
    CostsMore
}
