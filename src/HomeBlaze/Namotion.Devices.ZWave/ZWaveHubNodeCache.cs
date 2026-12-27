using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.ZWave.NodeCache;

namespace Namotion.Devices.ZWave;

/// <summary>
/// The node cache of one connection of a <see cref="ZWaveHub"/>, in <c>NodeCache</c> of the hub's data folder. The folder
/// is requested only once the controller loads or saves: a load without a data folder id finds nothing, and a save gets
/// the folder and so the id, so that a hub that never reaches its stick keeps its configuration unchanged. A folder that
/// cannot be gotten is logged, and the cache is then not used in this connection.
/// </summary>
internal sealed class ZWaveHubNodeCache(ZWaveHub hub, ILogger logger) : IZWaveNodeCache
{
    // The controller calls the load during the connect and the saves after it, one at a time.
    private JsonFileNodeCache? _cache;
    private bool _isUnavailable;

    /// <inheritdoc />
    public async ValueTask<ZWaveNetworkSnapshot?> LoadAsync(uint homeId, CancellationToken cancellationToken)
    {
        if (hub.DataDirectoryId is null || await GetCacheAsync(cancellationToken) is not { } cache)
        {
            return null;
        }

        return await cache.LoadAsync(homeId, cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask SaveAsync(uint homeId, ZWaveNetworkSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (await GetCacheAsync(cancellationToken) is { } cache)
        {
            await cache.SaveAsync(homeId, snapshot, cancellationToken);
        }
    }

    private async ValueTask<JsonFileNodeCache?> GetCacheAsync(CancellationToken cancellationToken)
    {
        if (_cache is not null || _isUnavailable)
        {
            return _cache;
        }

        try
        {
            if (await hub.GetDataDirectoryAsync(cancellationToken) is { } directory)
            {
                _cache = new JsonFileNodeCache(Path.Combine(directory, "NodeCache"));
            }
            else
            {
                _isUnavailable = true;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _isUnavailable = true;
            hub.TryRun(() => logger.LogWarning(exception, "Getting the data folder of the Z-Wave hub failed, so the node cache is not used until the next connection."));
        }

        return _cache;
    }
}
