namespace HomeBlaze.Energy.Loads.Setpoints;

/// <summary>
/// The powers a flexible load can draw while it runs.
/// </summary>
/// <param name="Phases">The number of phases the load draws from, 1 or 3.</param>
internal abstract record LoadPowerModel(int Phases)
{
    /// <summary>The number of phases the load draws from, 1 or 3.</summary>
    public int Phases { get; } = Phases is 1 or 3
        ? Phases
        : throw new ArgumentOutOfRangeException(nameof(Phases), Phases, "Phases must be 1 or 3.");

    /// <summary>The least a running load draws, in W.</summary>
    public abstract decimal MinimumPower { get; }

    /// <summary>The most a running load draws, in W.</summary>
    public abstract decimal MaximumPower { get; }

    /// <summary>The largest supported power not above <paramref name="power"/>, never below <see cref="MinimumPower"/>.</summary>
    public abstract decimal RoundDown(decimal power);

    /// <summary>The smallest supported power not below <paramref name="power"/>, never above <see cref="MaximumPower"/>.</summary>
    public abstract decimal RoundUp(decimal power);
}
