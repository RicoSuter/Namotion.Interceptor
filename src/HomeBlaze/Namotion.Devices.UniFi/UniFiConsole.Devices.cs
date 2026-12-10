using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Devices.UniFi;

public partial class UniFiConsole
{
    // Read and written by the polling loop only.
    private bool _isDeviceLinkFailureLogged;

    /// <summary>
    /// Sets <see cref="UniFiClient.DevicePath"/> of every client to the subject that
    /// <see cref="UniFiDeviceMatcher"/> finds for it. Does nothing without a registry and a path resolver.
    /// Called by the polling loop only.
    /// </summary>
    internal void ApplyDevicePaths()
    {
        var context = ((IInterceptorSubject)this).Context;
        var registry = context.TryGetService<ISubjectRegistry>();
        var pathResolver = context.TryGetService<ISubjectPathResolver>();
        if (registry is null || pathResolver is null)
        {
            return;
        }

        var clients = Clients.Values;
        var devices = UniFiDeviceMatcher.Match(registry.KnownSubjects.Keys, clients);
        foreach (var client in clients)
        {
            client.DevicePath = devices.TryGetValue(client, out var device)
                ? pathResolver.GetPath(device, PathStyle.Canonical)
                : null;
        }
    }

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
