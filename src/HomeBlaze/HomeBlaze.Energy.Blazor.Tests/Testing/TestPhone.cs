using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Messaging;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>A phone that could get messages.</summary>
[InterceptorSubject]
public partial class TestPhone : INotificationPublisher, ITitleProvider
{
    public partial string? Title { get; set; }

    // Nothing is sent in these tests.
    public Task<NotificationResult> SendNotificationAsync(Notification notification, CancellationToken cancellationToken) => throw new NotSupportedException();
}
