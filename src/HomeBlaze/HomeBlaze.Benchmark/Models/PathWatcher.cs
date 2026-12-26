using System;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Benchmark.Models;

/// <summary>A derived property that resolves a path, as a widget or a page expression does.</summary>
[InterceptorSubject]
public partial class PathWatcher
{
    /// <summary>A dependency of <see cref="Resolved"/> that is not on any path; incrementing it recalculates the property.</summary>
    public partial int Trigger { get; set; }

    public Func<object?>? Resolve { get; init; }

    [Derived]
    public object? Resolved
    {
        get
        {
            _ = Trigger;
            return Resolve?.Invoke();
        }
    }
}
