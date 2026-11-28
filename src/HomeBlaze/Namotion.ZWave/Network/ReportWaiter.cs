using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Network;

/// <summary>Waits for the report of one endpoint, command class and command that a predicate accepts.</summary>
internal sealed class ReportWaiter
{
    private readonly TaskCompletionSource<IZWaveCommand> _report = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ZWaveCommandClassId _commandClass;
    private readonly byte _command;
    private readonly Func<IZWaveCommand, bool> _matches;

    private ReportWaiter(byte endpoint, ZWaveCommandClassId commandClass, byte command, Func<IZWaveCommand, bool> matches, string description)
    {
        Endpoint = endpoint;
        _commandClass = commandClass;
        _command = command;
        _matches = matches;
        Description = description;
    }

    /// <summary>Completes with the first matching report, or faults with the exception of the predicate.</summary>
    public Task<IZWaveCommand> Report => _report.Task;

    public byte Endpoint { get; }

    /// <summary>Names the Get and the report for the timeout message.</summary>
    public string Description { get; }

    /// <summary>
    /// Completes the waiter when the command matches and the waiter is not completed yet; a predicate that throws fails
    /// it. Returns whether this call completed it. Never throws.
    /// </summary>
    public bool TryComplete(ZWaveReceivedCommand received)
    {
        if (received.Endpoint != Endpoint || received.Command.CommandClass != _commandClass || received.Command.Command != _command)
        {
            return false;
        }

        try
        {
            if (!_matches(received.Command))
            {
                return false;
            }
        }
        catch (Exception exception)
        {
            return _report.TrySetException(exception);
        }

        return _report.TrySetResult(received.Command);
    }

    /// <summary>A waiter for a <typeparamref name="TReport"/> of the endpoint for which <paramref name="predicate"/> holds.</summary>
    public static ReportWaiter Create<TReport>(byte endpoint, Func<TReport, bool>? predicate, IZWaveCommand request)
        where TReport : class, IZWaveCommand<TReport> =>
        new(endpoint, TReport.CommandClassId, TReport.CommandId,
            command => command is TReport report && (predicate?.Invoke(report) ?? true),
            $"{request.GetType().Name} with {typeof(TReport).Name}");
}
