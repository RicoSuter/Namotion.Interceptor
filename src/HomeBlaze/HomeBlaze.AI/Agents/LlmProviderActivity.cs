namespace HomeBlaze.AI.Agents;

/// <summary>
/// The activity of an <see cref="ILlmProvider"/> since it was created, which the provider shows as its state: the
/// handlers of its <see cref="ILlmProvider.ConfigurationChanged"/> event, one for each agent that holds a backend from
/// it, and the tokens its backends used. Each change is published through the callbacks of the constructor.
/// </summary>
/// <remarks>
/// The members are thread-safe. The callbacks run under a lock, one at a time and in the order of the changes, so the
/// last published values are the current ones; they must only publish the values, not block or call back into this
/// instance. When they write intercepted properties, the synchronous change subscribers of those properties run under
/// the lock as well and must neither block nor call back into the provider.
/// </remarks>
public sealed class LlmProviderActivity
{
    private readonly Lock _lock = new();
    private readonly Action<int> _publishHandlerCount;
    private readonly Action<long, long> _publishTokenCounts;

    // Written under the lock; raising reads it without, as a delegate is immutable.
    private Action? _configurationChanged;
    private long _inputTokens;
    private long _outputTokens;

    /// <param name="publishHandlerCount">Gets the number of handlers of the configuration event after it changed.</param>
    /// <param name="publishTokenCounts">Gets the input and output token totals after they changed.</param>
    public LlmProviderActivity(Action<int> publishHandlerCount, Action<long, long> publishTokenCounts)
    {
        _publishHandlerCount = publishHandlerCount;
        _publishTokenCounts = publishTokenCounts;
    }

    /// <summary>Adds a handler of the configuration event; null does nothing.</summary>
    public void AddConfigurationChangedHandler(Action? handler)
    {
        if (handler is null)
        {
            return;
        }

        lock (_lock)
        {
            _configurationChanged += handler;
            _publishHandlerCount(CountHandlers(_configurationChanged));
        }
    }

    /// <summary>Removes a handler of the configuration event; one that was not added does nothing.</summary>
    public void RemoveConfigurationChangedHandler(Action? handler)
    {
        if (handler is null)
        {
            return;
        }

        lock (_lock)
        {
            var previous = _configurationChanged;
            _configurationChanged -= handler;
            if (!ReferenceEquals(previous, _configurationChanged))
            {
                _publishHandlerCount(CountHandlers(_configurationChanged));
            }
        }
    }

    /// <summary>Invokes the handlers of the configuration event on the calling thread, outside the lock.</summary>
    public void RaiseConfigurationChanged() => Volatile.Read(ref _configurationChanged)?.Invoke();

    /// <summary>
    /// Adds the tokens of a model call, such as a turn or a history summary, to the totals. Input tokens include cache
    /// reads and writes. Null does nothing.
    /// </summary>
    public void RecordUsage(AgentUsage? usage)
    {
        if (usage is null)
        {
            return;
        }

        var inputTokens = usage.InputTokens + usage.CacheReadInputTokens + usage.CacheCreationInputTokens;
        var outputTokens = usage.OutputTokens;
        if (inputTokens == 0 && outputTokens == 0)
        {
            return;
        }

        lock (_lock)
        {
            _inputTokens += inputTokens;
            _outputTokens += outputTokens;
            _publishTokenCounts(_inputTokens, _outputTokens);
        }
    }

    private static int CountHandlers(Action? handlers)
    {
        var count = 0;
        foreach (var _ in Delegate.EnumerateInvocationList(handlers))
        {
            count++;
        }

        return count;
    }
}
