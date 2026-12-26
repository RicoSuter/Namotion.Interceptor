using Microsoft.Extensions.Logging;
using Namotion.Matter;

namespace Namotion.Devices.Matter.Commissioning;

/// <summary>
/// Tracks the commissioning requests whose callers stopped waiting until the server answers them or their connection
/// ends, and logs how each ended.
/// </summary>
/// <param name="logger">The logger of the controller.</param>
internal sealed class MatterCanceledCommissionings(ILogger logger)
{
    private readonly Lock _lock = new();

    // Keyed by request, with the connection it was sent on: a request of an ended connection fails when that connection
    // is disposed, which can be observed after a new connection started, so only requests of the asking connection count.
    private readonly Dictionary<Task<ulong>, IMatterController> _running = [];

    /// <summary>Gets whether a request on the connection whose caller stopped waiting still runs.</summary>
    public bool IsAnyRunning(IMatterController connection)
    {
        lock (_lock)
        {
            return _running.ContainsValue(connection);
        }
    }

    /// <summary>Tracks a request on the connection whose caller stopped waiting.</summary>
    public void Track(IMatterController connection, Task<ulong> request, bool searchedBluetooth)
    {
        lock (_lock)
        {
            _running[request] = connection;
        }

        _ = ObserveAsync(request, searchedBluetooth);
    }

    private async Task ObserveAsync(Task<ulong> request, bool searchedBluetooth)
    {
        await ((Task)request).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        // Before the outcome is logged, so that whoever sees it logged also sees the request no longer running.
        lock (_lock)
        {
            _running.Remove(request);
        }

        Log(request, searchedBluetooth);
    }

    private void Log(Task<ulong> request, bool searchedBluetooth)
    {
        try
        {
            var nodeId = request.GetAwaiter().GetResult();
            logger.LogInformation("Commissioning Matter node {NodeId} succeeded after its caller stopped waiting.", nodeId);
        }
        catch (MatterException exception)
        {
            MatterCommissioning.LogFailure(logger, exception, searchedBluetooth);
        }
        catch (InvalidOperationException exception)
        {
            logger.LogInformation(exception, "A commissioning that its caller stopped waiting for ended: {Reason}", exception.Message);
        }
        catch (Exception exception)
        {
            // Caught, so that no exception of a request nobody waits for goes unobserved.
            logger.LogWarning(exception, "A commissioning that its caller stopped waiting for failed.");
        }
    }
}
