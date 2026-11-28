using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

public sealed partial record NotificationReport
{
    private const byte IdleEvent = 0x00;

    /// <summary>Gets the definition of the notification type, or null for a version 1 alarm or an unknown type.</summary>
    public ZWaveNotificationTypeDefinition? TypeDefinition => NotificationType is { } type ? ZWaveNotificationTypes.Get((byte)type) : null;

    /// <summary>Gets whether the event is idle: the state named by the first event parameter (if any) is over.</summary>
    public bool IsIdle => Event == IdleEvent;

    /// <summary>Gets the state variable the event sets, or for an idle event the variable that became idle.</summary>
    public ZWaveNotificationVariable? Variable => FindState()?.Variable;

    /// <summary>Gets the state the event sets, or null for an idle event, a stateless event or an unknown event.</summary>
    public ZWaveNotificationState? State => IsIdle ? null : FindState()?.State;

    /// <summary>Gets the stateless event, or null when the event sets a state or is unknown.</summary>
    public ZWaveNotificationEvent? EventDefinition => Event is { } value ? TypeDefinition?.GetEvent(value) : null;

    private byte? StateValue => Event switch
    {
        null => null,
        IdleEvent => EventParameter is { Length: >= 1 } parameter ? parameter.Span[0] : null,
        var value => value
    };

    private (ZWaveNotificationVariable Variable, ZWaveNotificationState State)? FindState()
        => StateValue is { } value && TypeDefinition is { } definition && definition.TryGetState(value, out var variable, out var state)
            ? (variable, state)
            : null;
}

public sealed partial record NotificationSupportedReport
{
    /// <summary>Gets the supported notification types.</summary>
    public ImmutableArray<NotificationType> GetSupportedNotificationTypes()
        => [.. ZWaveBitMask.GetSetBits(BitMask.Span, 0).Select(type => (NotificationType)type)];
}

public sealed partial record NotificationEventSupportedReport
{
    /// <summary>Gets the supported events of the notification type.</summary>
    public ImmutableArray<byte> GetSupportedEvents() => [.. ZWaveBitMask.GetSetBits(BitMask.Span, 0).Select(notificationEvent => (byte)notificationEvent)];
}
