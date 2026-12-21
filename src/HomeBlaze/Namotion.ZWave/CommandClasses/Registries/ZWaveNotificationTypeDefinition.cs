using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// A Notification type with its state variables and its stateless events.
/// </summary>
public sealed record ZWaveNotificationTypeDefinition(byte Key, string Name, ImmutableArray<ZWaveNotificationVariable> Variables, ImmutableArray<ZWaveNotificationEvent> Events)
{
    /// <summary>
    /// Finds the state variable that the event value <paramref name="value"/> sets.
    /// </summary>
    public bool TryGetState(byte value, [NotNullWhen(true)] out ZWaveNotificationVariable? variable, [NotNullWhen(true)] out ZWaveNotificationState? state)
    {
        foreach (var candidate in Variables)
        {
            foreach (var candidateState in candidate.States)
            {
                if (candidateState.Value == value)
                {
                    variable = candidate;
                    state = candidateState;
                    return true;
                }
            }
        }

        variable = null;
        state = null;
        return false;
    }

    /// <summary>Gets a stateless event, or null when the value is no stateless event of this type.</summary>
    public ZWaveNotificationEvent? GetEvent(byte value)
    {
        foreach (var notificationEvent in Events)
        {
            if (notificationEvent.Value == value)
            {
                return notificationEvent;
            }
        }

        return null;
    }
}

/// <summary>
/// A group of notification states that describe one logical variable, such as "Door state".
/// </summary>
/// <param name="Name">The name of the variable.</param>
/// <param name="CanBeIdle">Whether an idle notification resets the variable; false when the states replace each other (open, closed).</param>
/// <param name="States">The states the variable can take.</param>
public sealed record ZWaveNotificationVariable(string Name, bool CanBeIdle, ImmutableArray<ZWaveNotificationState> States);

/// <summary>A state of a notification variable.</summary>
public sealed record ZWaveNotificationState(byte Value, string Label);

/// <summary>A stateless notification event.</summary>
public sealed record ZWaveNotificationEvent(byte Value, string Label);
