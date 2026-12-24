namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>What happens to a command that is sent to a <see cref="SteerableCharger"/>.</summary>
public enum CommandResult
{
    /// <summary>It takes effect.</summary>
    Accepted,

    /// <summary>It is accepted but never takes effect.</summary>
    AcceptedButLost,

    /// <summary>It fails but takes effect later.</summary>
    FailedButDelayed,

    /// <summary>It fails and never takes effect.</summary>
    Failed
}
