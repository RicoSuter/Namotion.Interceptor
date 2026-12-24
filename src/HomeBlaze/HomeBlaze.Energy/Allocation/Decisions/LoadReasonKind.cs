namespace HomeBlaze.Energy.Allocation.Decisions;

/// <summary>
/// Why a load got its setpoint.
/// </summary>
public enum LoadReasonKind
{
    /// <summary>The mode of the load is Off.</summary>
    SwitchedOff,

    /// <summary>
    /// The load is not ready or its power model is unknown. The setpoint is then Off in every mode, also in Normal and Fast. The caller decides
    /// whether to send it to the load.
    /// </summary>
    NotReady,

    /// <summary>The mode of the load is Normal.</summary>
    Normal,

    /// <summary>The mode of the load is Fast.</summary>
    Fast,

    /// <summary>The load needs its maximum power now, because it is below its minimum level.</summary>
    BelowMinimumLevel,

    /// <summary>The surplus covers the minimum power of the load.</summary>
    OnSurplus,

    /// <summary>The surplus covers the minimum power only together with the grid permission.</summary>
    OnGridAllowance,

    /// <summary>The surplus does not cover the minimum power, but the house battery may supply the load.</summary>
    OnBattery,

    /// <summary>The load is off until something covers its minimum power.</summary>
    WaitingForSurplus,

    /// <summary>The load starts when its start delay ends.</summary>
    StartingSoon,

    /// <summary>Nothing covers the minimum power anymore, and the load stops when its stop delay ends.</summary>
    StoppingSoon,

    /// <summary>Nothing covers the minimum power anymore, but the load runs until its minimum on time ends.</summary>
    KeptRunning,

    /// <summary>The load could start, but stays off until its minimum off time ends.</summary>
    WaitingAfterStop,

    /// <summary>Nothing covers the minimum power, but the load is set to stay at it.</summary>
    KeptAtMinimum,

    /// <summary>The load is off or gets less than it could, only because a circuit has no room for more.</summary>
    LimitedByCircuit,

    /// <summary>The load draws less than it could get, so it only takes what it draws from the surplus.</summary>
    DrawsLess,

    /// <summary>The load needs its maximum power now, because its level is not known and it is set to get this power then.</summary>
    UnknownLevel
}
