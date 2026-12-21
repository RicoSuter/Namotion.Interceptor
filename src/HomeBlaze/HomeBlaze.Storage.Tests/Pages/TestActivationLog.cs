using System.Collections.Concurrent;
using Namotion.Interceptor;

namespace HomeBlaze.Storage.Tests.Pages;

/// <summary>The subjects that a <see cref="TestActivatable"/> created a hosted service for.</summary>
public sealed class TestActivationLog
{
    private readonly ConcurrentQueue<IInterceptorSubject> _created = new();

    public IReadOnlyCollection<IInterceptorSubject> CreatedFor => _created.ToArray();

    public void Created(IInterceptorSubject subject) => _created.Enqueue(subject);
}
