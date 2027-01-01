using HomeBlaze.History.Abstractions;

namespace HomeBlaze.History.Tests;

/// <summary>A history engine that keeps what it is asked to record.</summary>
public sealed class CapturingHistoryRecorder : IHistoryRecorder
{
    public List<(string Path, object? Value, Type Type, DateTimeOffset Timestamp)> Samples { get; } = [];

    public List<(string Path, object? Value, DateTimeOffset Timestamp)> Corrections { get; } = [];

    public List<(string FromPath, string ToPath)> Moves { get; } = [];

    public bool TryRecord(string propertyPath, DateTimeOffset timestamp, object? value, Type propertyType)
    {
        Samples.Add((propertyPath, value, propertyType, timestamp));
        return true;
    }

    public bool TryRecordCorrection(string propertyPath, DateTimeOffset timestamp, object? value, Type propertyType)
    {
        Corrections.Add((propertyPath, value, timestamp));
        return true;
    }

    public void RecordMove(DateTimeOffset timestamp, string fromPath, string toPath) => Moves.Add((fromPath, toPath));
}
