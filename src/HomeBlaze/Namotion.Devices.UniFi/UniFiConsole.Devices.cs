using Microsoft.Extensions.Logging;
using Namotion.Devices.Networking;
using Namotion.Interceptor;

namespace Namotion.Devices.UniFi;

public partial class UniFiConsole
{
    // Read and written by the polling loop only.
    private bool _isDeviceLinkFailureLogged;

    /// <summary>
    /// Matches the clients to the subjects of their devices by their name, which is the host name unless renamed on
    /// the console; the console and its devices are never matched.
    /// </summary>
    internal static readonly NetworkDeviceMatcher<UniFiClient> DeviceMatcher = new(
        static client => client.Name,
        static subject => subject is UniFiConsole or UniFiDevice,
        static (client, devicePath) => client.DevicePath = devicePath);

    /// <summary>
    /// Sets <see cref="UniFiClient.DevicePath"/> of every client, see
    /// <see cref="NetworkDeviceMatcher{TClient}.ApplyDevicePaths"/>. Called by the polling loop only.
    /// </summary>
    private void ApplyDevicePaths() => DeviceMatcher.ApplyDevicePaths(((IInterceptorSubject)this).Context, Clients.Values);

    private void TryApplyDevicePaths()
    {
        // Linking reads other subjects, so a failure there says nothing about the console and does not fail the poll.
        try
        {
            ApplyDevicePaths();
            _isDeviceLinkFailureLogged = false;
        }
        catch (Exception exception)
        {
            if (!_isDeviceLinkFailureLogged)
            {
                _isDeviceLinkFailureLogged = true;
                _logger.LogWarning(exception, "UniFi console {HostAddress}: linking the clients to their devices failed.", HostAddress);
            }
        }
    }
}
