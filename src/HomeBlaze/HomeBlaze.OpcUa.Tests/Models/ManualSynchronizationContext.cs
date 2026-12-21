using System.Collections.Concurrent;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.OpcUa.Tests.Models;

/// <summary>Runs the continuations of an asynchronous method one by one, when the test says so.</summary>
internal sealed class ManualSynchronizationContext : SynchronizationContext
{
    // Never disposed, because a late thread may still post to it.
    private readonly BlockingCollection<Action> _continuations = new();

    public override void Post(SendOrPostCallback d, object? state) => _continuations.Add(() => d(state));

    /// <summary>Runs <paramref name="start"/> up to its first wait.</summary>
    public Task Start(Func<Task> start)
    {
        var task = Task.CompletedTask;
        RunInContext(() => task = start());
        return task;
    }

    /// <summary>Waits for the next continuation and runs it up to the next wait.</summary>
    public void RunNext()
    {
        Assert.True(_continuations.TryTake(out var continuation, TestTimeouts.Default), "Nothing woke the method.");
        RunInContext(continuation);
    }

    private void RunInContext(Action action)
    {
        var previous = Current;
        SetSynchronizationContext(this);
        try
        {
            action();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }
}
