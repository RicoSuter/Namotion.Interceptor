using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Control.Ownership;
using Namotion.Interceptor;

namespace HomeBlaze.Energy.Control.Notices;

/// <summary>
/// Devices that an energy manager has controlled and that cannot be found anymore, so that they were left as they were.
/// </summary>
public static class LeftDevices
{
    /// <summary>
    /// Deletes what is saved about a missing device, because its owner has checked it. It is not given back when it is there again.
    /// </summary>
    /// <param name="manager">The energy manager, which must be in the graph of the host.</param>
    /// <param name="deviceKey">The <see cref="ControlNotice.DeviceKey"/> of a notice. One without saved data changes nothing.</param>
    /// <exception cref="InvalidOperationException">The device is there again, so it is given back.</exception>
    /// <exception cref="IOException">The file cannot be read or deleted.</exception>
    /// <exception cref="UnauthorizedAccessException">The file cannot be read or deleted.</exception>
    public static void Forget(EnergyManager manager, string deviceKey)
    {
        var dataDirectory = ((IInterceptorSubject)manager).Context.TryGetService<IDataDirectoryProvider>()?.DataDirectory;
        if (dataDirectory is null)
        {
            return;
        }

        Forget(manager, ManagerRegistry.Get(manager.PathResolver), dataDirectory, deviceKey);
        manager.ControlWorker.Notify();
    }

    /// <inheritdoc cref="Forget(EnergyManager, string)"/>
    internal static void Forget(EnergyManager manager, ManagerRegistry registry, string dataDirectory, string deviceKey)
    {
        var store = registry.GetStore(dataDirectory);
        if (store.FindLoad(deviceKey) is not { } saved)
        {
            return;
        }

        if (new DeviceFinder(manager).FindPath(saved) is not null)
        {
            throw new InvalidOperationException("The device is there again, so the energy manager gives it back.");
        }

        store.Delete(deviceKey);
    }
}
