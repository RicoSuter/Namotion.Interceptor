using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Components.Tests.Models;

/// <summary>A subject whose operations run until the test completes them.</summary>
[InterceptorSubject]
public partial class HeldOperationSubject
{
    public TaskCompletionSource Completion { get; } = new();

    /// <summary>How often <see cref="ShowAsync"/> was called.</summary>
    public int ShowCount { get; private set; }

    [Operation]
    public Task RunAsync() => Completion.Task;

    /// <summary>Stands for an operation that shows a dialog until the person closes it.</summary>
    [Operation(RequiresUserInterface = true)]
    public Task ShowAsync()
    {
        ShowCount++;
        return Completion.Task;
    }
}
