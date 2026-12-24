namespace HomeBlaze.Energy.Control.Notices;

/// <summary>
/// What a page does with a <see cref="ControlNotice"/>.
/// </summary>
public enum ControlNoticeKind
{
    /// <summary>It explains what happens now.</summary>
    Information,

    /// <summary>The owner should look at it.</summary>
    Warning,

    /// <summary>Nothing is controlled because of it.</summary>
    Error,

    /// <summary>An error that the owner corrects in the settings.</summary>
    InvalidConfiguration,

    /// <summary>A warning about a meter or battery, which counts once the control is in <see cref="ControlState.DataMissing"/>.</summary>
    SurplusUnknown,

    /// <summary>A warning about a circuit that only the manager protects. It does not count while another manager controls the loads.</summary>
    CircuitUnprotected
}
