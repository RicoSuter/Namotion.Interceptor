using Microsoft.Extensions.Logging;
using Namotion.Devices.Networking;
using Namotion.Interceptor;

namespace Namotion.Devices.UniFi.Merge;

/// <summary>
/// Links the clients of a <see cref="UniFiConsole"/> to the subjects of their devices. Called by the polling loop only.
/// </summary>
internal sealed class UniFiClientDeviceLinker
{
    /// <summary>
    /// Matches the clients to the subjects of their devices by their name, which is the host name unless renamed on
    /// the console; the console and its devices are never matched.
    /// </summary>
    internal static readonly NetworkDeviceMatcher<UniFiClient> DeviceMatcher = new(
        static client => client.Name,
        static subject => subject is UniFiConsole or UniFiDevice,
        static (client, devicePath) => client.DevicePath = devicePath);

    private readonly UniFiConsole _console;
    private readonly ILogger _logger;

    // Read and written by the polling loop only.
    private bool _isDeviceLinkFailureLogged;

    public UniFiClientDeviceLinker(UniFiConsole console, ILogger logger)
    {
        _console = console;
        _logger = logger;
    }

    public void TryApplyDevicePaths()
    {
        // Linking reads other subjects, so a failure there says nothing about the console and does not fail the poll.
        try
        {
            DeviceMatcher.ApplyDevicePaths(((IInterceptorSubject)_console).Context, _console.Clients.Values);
            _isDeviceLinkFailureLogged = false;
        }
        catch (Exception exception)
        {
            if (!_isDeviceLinkFailureLogged)
            {
                _isDeviceLinkFailureLogged = true;
                _logger.LogWarning(exception, "UniFi console {HostAddress}: linking the clients to their devices failed.", _console.HostAddress);
            }
        }
    }
}
