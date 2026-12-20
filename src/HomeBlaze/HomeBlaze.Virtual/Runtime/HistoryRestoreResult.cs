namespace HomeBlaze.Virtual.Runtime;

/// <summary>
/// The answer of <see cref="HistoryRestore"/>: what it still waits for, or the last recorded number, which is null when
/// none is recorded.
/// </summary>
internal readonly record struct HistoryRestoreResult(double? Value, string? WaitingFor)
{
    /// <summary>Whether history can tell the last recorded number, or that there is none.</summary>
    public bool IsReady => WaitingFor is null;
}
