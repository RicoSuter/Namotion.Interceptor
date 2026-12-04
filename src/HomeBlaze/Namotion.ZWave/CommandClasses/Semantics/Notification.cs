using System.Collections.Immutable;

namespace Namotion.ZWave.CommandClasses;

public sealed partial record NotificationReport
{
    private const byte IdleEvent = 0x00;

    // The answer to a Get when no notification of the type is pending: the event "unknown event", or the status "no pending notifications".
    private const byte NoPendingEvent = 0xFE;

    /// <summary>Gets the definition of the notification type, or null for a version 1 alarm or an unknown type.</summary>
    public ZWaveNotificationTypeDefinition? TypeDefinition => NotificationType is { } type ? ZWaveNotificationTypes.Get((byte)type) : null;

    /// <summary>
    /// Gets whether the event is idle: the state named by the first event parameter (if any) is over. A report that no
    /// notification is pending (the event 0xFE or the status <see cref="NotificationStatus.NoPendingNotifications"/>) is
    /// idle for the whole type, without a variable.
    /// </summary>
    public bool IsIdle => Event == IdleEvent || IsNoPendingNotification;

    /// <summary>Gets the state variable the event sets, or for an idle event the variable that became idle.</summary>
    public ZWaveNotificationVariable? Variable => FindState()?.Variable;

    /// <summary>Gets the state the event sets, or null for an idle event, a stateless event or an unknown event.</summary>
    public ZWaveNotificationState? State => IsIdle ? null : FindState()?.State;

    /// <summary>Gets the stateless event, or null when the event sets a state, is unknown or no notification is pending.</summary>
    public ZWaveNotificationEvent? EventDefinition => Event is { } value && !IsNoPendingNotification ? TypeDefinition?.GetEvent(value) : null;

    private bool IsNoPendingNotification => Event == NoPendingEvent || NotificationStatus == CommandClasses.NotificationStatus.NoPendingNotifications;

    private byte? StateValue => Event switch
    {
        null => null,
        _ when IsNoPendingNotification => null,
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
    /// <summary>Gets the supported notification types; bits beyond type 255 are left out.</summary>
    public ImmutableArray<NotificationType> GetSupportedNotificationTypes()
        => [.. ZWaveBitMask.GetSetBits(BitMask.Span, 0).Where(type => type <= byte.MaxValue).Select(type => (NotificationType)type)];
}

public sealed partial record NotificationEventSupportedReport
{
    /// <summary>Gets the supported events of the notification type; bits beyond event 255 are left out.</summary>
    public ImmutableArray<byte> GetSupportedEvents() => [.. ZWaveBitMask.GetSetBits(BitMask.Span, 0).Where(notificationEvent => notificationEvent <= byte.MaxValue).Select(notificationEvent => (byte)notificationEvent)];
}
