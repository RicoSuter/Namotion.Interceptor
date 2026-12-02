using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>Waits for the report of one endpoint and type that a predicate accepts.</summary>
internal abstract class ReportWaiter
{
    private readonly TaskCompletionSource<IZWaveCommand> _report = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private protected ReportWaiter(byte endpoint)
    {
        Endpoint = endpoint;
    }

    /// <summary>
    /// Completes with the first matching report, or faults with the exception of the predicate, which is marked as observed.
    /// </summary>
    public Task<IZWaveCommand> Report => _report.Task;

    public byte Endpoint { get; }

    /// <summary>Names the Get and the report for the timeout message.</summary>
    public abstract string Description { get; }

    /// <summary>
    /// Completes the waiter when the command matches and the waiter is not completed yet; a predicate that throws fails
    /// it. Returns whether this call completed it. Never throws.
    /// </summary>
    public bool TryComplete(ZWaveReceivedCommand received)
    {
        if (received.Endpoint != Endpoint)
        {
            return false;
        }

        try
        {
            if (!Matches(received.Command))
            {
                return false;
            }
        }
        catch (Exception exception)
        {
            if (!_report.TrySetException(exception))
            {
                return false;
            }

            // The Get may already have failed, such as when the node acknowledged no attempt, so nobody awaits the report.
            _ = _report.Task.Exception;
            return true;
        }

        return _report.TrySetResult(received.Command);
    }

    /// <summary>A waiter for a <typeparamref name="TReport"/> of the endpoint for which <paramref name="predicate"/> holds.</summary>
    public static ReportWaiter Create<TReport>(byte endpoint, Func<TReport, bool>? predicate, IZWaveCommand request)
        where TReport : class, IZWaveCommand<TReport> =>
        new ReportWaiter<TReport>(endpoint, predicate, request.GetType());

    private protected abstract bool Matches(IZWaveCommand command);
}

internal sealed class ReportWaiter<TReport> : ReportWaiter
    where TReport : class, IZWaveCommand<TReport>
{
    private readonly Func<TReport, bool>? _predicate;
    private readonly Type _requestType;

    public ReportWaiter(byte endpoint, Func<TReport, bool>? predicate, Type requestType)
        : base(endpoint)
    {
        _predicate = predicate;
        _requestType = requestType;
    }

    public override string Description => $"{_requestType.Name} with {typeof(TReport).Name}";

    // An UnknownCommand with the report's IDs, such as a malformed report, is no TReport.
    private protected override bool Matches(IZWaveCommand command) =>
        command is TReport report && (_predicate?.Invoke(report) ?? true);
}
