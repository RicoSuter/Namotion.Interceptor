namespace Namotion.Interceptor.Connectors.Diagnostics;

/// <summary>
/// What a connector reports about the transport it drives. Read-only, lock-free, and no getter throws.
/// </summary>
/// <remarks>
/// This answers what the transport is doing. Whether the model can be trusted is a separate question
/// answered by <see cref="ISubjectSource.State"/>, so read them together: a reported network outage is
/// <see cref="IsOperational"/> false, while a connected source still loading is
/// <see cref="IsOperational"/> true with a state of
/// <see cref="Monitoring.SourceState.Synchronizing"/>. A connector that does not measure liveness
/// reads <see cref="IsOperational"/> null while it runs. See docs/connectors-monitoring.md.
/// </remarks>
public class ConnectorDiagnostics
{
    private readonly ConnectorMetrics _metrics;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectorDiagnostics"/> class.
    /// </summary>
    public ConnectorDiagnostics(ConnectorMetrics metrics)
    {
        _metrics = metrics ?? throw new ArgumentNullException(nameof(metrics));

        Throughput = new ThroughputDiagnostics(metrics.Incoming, metrics.Outgoing);
        OutboundChanges = new QueueDiagnostics(metrics.OutboundChanges);
    }

    /// <summary>
    /// Raised after <see cref="IsOperational"/> changed, an error was reported or a new run started. Nothing else raises
    /// it: gauges and counters, such as the throughput rates and queue depths, and the members a connector adds on its own
    /// diagnostics type have to be sampled, unless the connector has an event of its own for them.
    /// </summary>
    /// <remarks>
    /// The event is a signal without data: subscribe first, then read the current values once, and expect that one read
    /// covers several signals. Handlers run on the thread that made the change, which can be the one that starts or disposes
    /// the connector, on several threads at once, and possibly while the connector holds a lock of its own. A handler must
    /// therefore be thread-safe, return quickly and not block or start, stop or dispose the connector; let it wake the code
    /// that does the work. An exception of a handler is swallowed. A signal that is under way may still call a removed
    /// handler.
    /// </remarks>
    public event Action? Changed
    {
        add => _metrics.Changed += value;
        remove => _metrics.Changed -= value;
    }

    /// <summary>
    /// Gets a value indicating whether the transport is up and serving, or <c>null</c> while the
    /// connector is running and has not reported liveness. A stopped connector always reads
    /// <c>false</c>. What being up means is defined by each connector and documented on its own
    /// diagnostics type. It does not mean the model is in sync: see the remarks on this type.
    /// </summary>
    public bool? IsOperational => _metrics.IsOperational;

    /// <summary>
    /// Gets when <see cref="IsOperational"/> last changed, or <c>null</c> while liveness is still
    /// unavailable. Moves whenever the value moves, so the pair reads as "up since T" or "down since
    /// T", and clears with the value when a new epoch starts.
    /// </summary>
    public DateTimeOffset? OperationalChangeTime => _metrics.OperationalChangeTime;

    /// <summary>
    /// Gets the most recent error in either direction, or <c>null</c> if there has been none.
    /// Sticky: it survives recovery and is only cleared by a restart.
    /// </summary>
    public Exception? LastError => _metrics.LastError;

    /// <summary>
    /// Gets when the connector's current run began, or <c>null</c> if it has never started. This is
    /// the epoch every <c>Total</c> counter below is measured from. It does not move when the
    /// transport reconnects, only when the connector itself is stopped and started.
    /// </summary>
    public DateTimeOffset? StartTime => _metrics.StartTime;

    /// <summary>
    /// Gets the change rates in each direction.
    /// </summary>
    public ThroughputDiagnostics Throughput { get; }

    /// <summary>
    /// Gets the outbound change queue: subject changes waiting to be written to the external system.
    /// A growing depth means changes are produced faster than they can be flushed.
    /// </summary>
    public QueueDiagnostics OutboundChanges { get; }
}
