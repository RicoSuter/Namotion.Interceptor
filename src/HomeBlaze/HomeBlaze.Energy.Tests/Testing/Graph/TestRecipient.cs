using HomeBlaze.Abstractions.Messaging;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>A phone that gets messages, unless it cannot be reached.</summary>
[InterceptorSubject]
public partial class TestRecipient : INotificationPublisher
{
    private readonly List<Notification> _received = [];
    private readonly Lock _lock = new();
    private int _attemptCount;

    public bool IsReachable { get; set; } = true;

    /// <summary>How often somebody has tried to send a message.</summary>
    public int AttemptCount => Volatile.Read(ref _attemptCount);

    /// <summary>The texts of the received messages.</summary>
    public string[] Messages
    {
        get
        {
            lock (_lock)
            {
                return [.. _received.Select(notification => notification.Message)];
            }
        }
    }

    public Notification Last
    {
        get
        {
            lock (_lock)
            {
                return _received[^1];
            }
        }
    }

    public Task<NotificationResult> SendNotificationAsync(Notification notification, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _attemptCount);
        if (!IsReachable)
        {
            throw new HttpRequestException("No connection.");
        }

        lock (_lock)
        {
            _received.Add(notification);
        }

        return Task.FromResult(new NotificationResult());
    }
}
