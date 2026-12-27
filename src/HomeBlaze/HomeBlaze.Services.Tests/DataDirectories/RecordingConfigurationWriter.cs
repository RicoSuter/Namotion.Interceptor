using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Services.Tests.DataDirectories;

/// <summary>A configuration writer that records the subjects it is asked to write and returns a configurable result.</summary>
internal sealed class RecordingConfigurationWriter : IConfigurationWriter
{
    private readonly object _lock = new();
    private readonly List<IInterceptorSubject> _subjects = [];

    public bool Result { get; set; } = true;

    /// <summary>Awaited by every write before it returns, when set.</summary>
    public Task? Gate { get; set; }

    /// <summary>Makes a write wait for <see cref="Gate"/> also once it is cancelled, as a write queued behind another one does.</summary>
    public bool IgnoresCancellation { get; set; }

    public IReadOnlyList<IInterceptorSubject> Subjects
    {
        get
        {
            lock (_lock)
            {
                return [.. _subjects];
            }
        }
    }

    public async Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        // Taken at the start of the write, so that a test can set the result of a later write while this one is pending.
        var result = Result;
        lock (_lock)
        {
            _subjects.Add(subject);
        }

        if (Gate is { } gate)
        {
            await gate.WaitAsync(IgnoresCancellation ? CancellationToken.None : cancellationToken);
        }

        return result;
    }
}
