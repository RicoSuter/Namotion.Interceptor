using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Services.Clients;

namespace HomeBlaze.Installation.Tests.Testing;

public sealed class FakeClientCallbacks : IClientCircuitCallbacks
{
    private readonly Lock _lock = new();
    private readonly List<Notification> _notifications = [];
    private readonly List<string> _storedTokens = [];

    public bool FailsToShow { get; init; }

    /// <summary>
    /// Runs on the thread that stores a token, before the token is recorded.
    /// </summary>
    public Action? OnStoringToken { get; init; }

    public IReadOnlyList<Notification> Notifications
    {
        get
        {
            lock (_lock)
            {
                return [.. _notifications];
            }
        }
    }

    public IReadOnlyList<string> StoredTokens
    {
        get
        {
            lock (_lock)
            {
                return [.. _storedTokens];
            }
        }
    }

    public Task ShowNotificationAsync(Notification notification, CancellationToken cancellationToken)
    {
        if (FailsToShow)
        {
            throw new InvalidOperationException("The tab is gone.");
        }

        lock (_lock)
        {
            _notifications.Add(notification);
        }

        return Task.CompletedTask;
    }

    public Task StoreClientTokenAsync(string token)
    {
        OnStoringToken?.Invoke();
        lock (_lock)
        {
            _storedTokens.Add(token);
        }

        return Task.CompletedTask;
    }
}
