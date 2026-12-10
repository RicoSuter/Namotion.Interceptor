using Microsoft.Extensions.Logging;
using Namotion.Devices.Networking;
using Namotion.Interceptor;

namespace Namotion.Devices.FritzBox;

public partial class FritzBox
{
    // Read and written by the polling loop only.
    private bool _isDeviceLinkFailureLogged;

    /// <summary>
    /// Matches the clients to the subjects of their devices; the router and its access points are never matched.
    /// </summary>
    internal static readonly NetworkDeviceMatcher<FritzBoxClient> DeviceMatcher = new(
        static client => client.HostName,
        static subject => subject is FritzBox or FritzBoxAccessPoint,
        static (client, devicePath) => client.DevicePath = devicePath);

    /// <summary>
    /// Sets <see cref="FritzBoxClient.DevicePath"/> of every client, see
    /// <see cref="NetworkDeviceMatcher{TClient}.ApplyDevicePaths"/>. Called by the polling loop only.
    /// </summary>
    internal void ApplyDevicePaths() => DeviceMatcher.ApplyDevicePaths(((IInterceptorSubject)this).Context, Clients.Values);

    private void TryApplyDevicePaths()
    {
        // Linking reads other subjects, so a failure there says nothing about the router and does not fail the poll.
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
                _logger.LogWarning(exception, "FRITZ!Box {HostAddress}: linking the clients to their devices failed.", HostAddress);
            }
        }
    }
}
