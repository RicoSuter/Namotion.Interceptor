using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Automation.Tests.Testing;

/// <summary>A configuration writer that accepts every write and records the subjects it was asked to write.</summary>
internal sealed class RecordingConfigurationWriter : IConfigurationWriter
{
    private readonly List<IInterceptorSubject> _subjects = [];

    public IReadOnlyList<IInterceptorSubject> Subjects
    {
        get
        {
            lock (_subjects)
            {
                return [.. _subjects];
            }
        }
    }

    public Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        lock (_subjects)
        {
            _subjects.Add(subject);
        }

        return Task.FromResult(true);
    }
}
