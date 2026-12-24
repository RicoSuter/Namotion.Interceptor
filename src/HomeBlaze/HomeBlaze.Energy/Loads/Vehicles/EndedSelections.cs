using System.Collections.Immutable;
using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Loads.Vehicles;

/// <summary>
/// Ends the choices of the owner for cars that have left.
/// </summary>
internal static class EndedSelections
{
    /// <summary>
    /// Removes the picked car of every charger where a car was unplugged since it was picked. The recorded sessions know an unplugging also when it
    /// happened during a restart, and ignore a short one.
    /// </summary>
    /// <param name="loads">The loads by name.</param>
    /// <param name="sessions">The recorded sessions.</param>
    /// <param name="cancellationToken">Cancels saving the configuration.</param>
    public static async Task RemoveAsync(
        Dictionary<string, FlexibleLoadAdapter> loads, ImmutableArray<SessionResult> sessions, CancellationToken cancellationToken)
    {
        foreach (var (name, load) in loads)
        {
            if (load is ChargerLoad charger)
            {
                var lastUnpluggedAt = sessions.Where(session => session.LoadId == name).Max(session => session.UnpluggedAt);
                await charger.EndSelectionAsync(lastUnpluggedAt, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
