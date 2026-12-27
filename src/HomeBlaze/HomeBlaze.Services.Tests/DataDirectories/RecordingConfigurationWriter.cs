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
        lock (_lock)
        {
            _subjects.Add(subject);
        }

        if (Gate is { } gate)
        {
            await gate.WaitAsync(cancellationToken);
        }

        return Result;
    }
}
