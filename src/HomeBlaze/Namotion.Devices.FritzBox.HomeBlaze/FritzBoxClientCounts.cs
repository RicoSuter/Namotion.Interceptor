using HomeBlaze.Authorization.Abstractions;

namespace Namotion.Devices.FritzBox.HomeBlaze;

/// <summary>
/// Counts clients for a user over the clients the user is shown, unlike the derived counts of the router, which count
/// every client.
/// </summary>
internal static class FritzBoxClientCounts
{
    /// <summary>
    /// Counts the clients the user is shown, and of them the ones whose presence the user may read and that are present.
    /// </summary>
    public static (int Shown, int Present) Count(IUserPermissions permissions, IEnumerable<FritzBoxClient> clients)
    {
        var shown = 0;
        var present = 0;
        foreach (var client in clients)
        {
            if (!permissions.IsVisible(client))
            {
                continue;
            }

            shown++;
            if (permissions.TryRead(client, static client => client.IsPresent, out var isPresent) && isPresent == true)
            {
                present++;
            }
        }

        return (shown, present);
    }
}
