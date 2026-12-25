using Namotion.Interceptor.Testing;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// Records the lifecycle calls of hosted services as <c>"{name}:{phase}"</c> in call order.
/// </summary>
public sealed class LifecycleRecorder
{
    private readonly Lock _lock = new();
    private readonly List<string> _entries = [];

    public List<string> Entries
    {
        get
        {
            lock (_lock)
            {
                return [.. _entries];
            }
        }
    }

    public string[] EntriesOf(string name)
    {
        return Entries.Where(entry => entry.StartsWith(name + ":", StringComparison.Ordinal)).ToArray();
    }

    public void Record(string name, string phase)
    {
        lock (_lock)
        {
            _entries.Add($"{name}:{phase}");
        }
    }

    /// <summary>
    /// Waits until every one of <paramref name="entries"/> is recorded.
    /// </summary>
    public Task WaitForAsync(params string[] entries)
    {
        return AsyncTestHelpers.WaitUntilAsync(
            () => entries.All(Entries.Contains), () => string.Join(", ", Entries));
    }
}
