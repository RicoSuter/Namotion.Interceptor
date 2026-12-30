using Microsoft.JSInterop;

namespace HomeBlaze.Cameras.Components.Tests;

/// <summary>The JavaScript of a browser, or an object of it, that records what is called on it.</summary>
public sealed class TestScript : IJSRuntime, IJSObjectReference
{
    /// <summary>The names of the called functions.</summary>
    public List<string> Calls { get; } = [];

    public bool IsReleased { get; private set; }

    /// <summary>What every function returns.</summary>
    public TestScript? Result { get; init; }

    /// <summary>What every function throws, or null.</summary>
    public Exception? Failure { get; set; }

    /// <summary>What every function waits for before it returns.</summary>
    public Task Running { get; set; } = Task.CompletedTask;

    public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        Calls.Add(identifier);
        await Running;
        if (Failure is not null)
        {
            throw Failure;
        }

        return Result is TValue result ? result : default!;
    }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        InvokeAsync<TValue>(identifier, args);

    public ValueTask DisposeAsync()
    {
        IsReleased = true;
        return ValueTask.CompletedTask;
    }
}
