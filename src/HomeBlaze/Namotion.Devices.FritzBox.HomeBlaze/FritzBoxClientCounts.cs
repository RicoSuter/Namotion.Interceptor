using HomeBlaze.Authorization.Abstractions;

namespace Namotion.Devices.FritzBox.HomeBlaze;

/// <summary>
/// Counts clients for a user over the clients the user is shown, unlike the derived counts of the router, which count
/// every client.
/// </summary>
internal static class FritzBoxClientCounts
{
    /// <summary>Counts the clients whose presence the user may read and that are present.</summary>
    public static int CountPresent(IUserPermissions permissions, IEnumerable<FritzBoxClient> clients)
    {
        var count = 0;
        foreach (var client in clients)
        {
            if (permissions.TryRead(client, static client => client.IsPresent, out var isPresent) && isPresent == true)
            {
                count++;
            }
        }

        return count;
    }
}
