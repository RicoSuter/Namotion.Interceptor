using Microsoft.Extensions.Logging;
using Namotion.Matter;

namespace Namotion.Devices.Matter.Commissioning;

/// <summary>
/// Tracks the commissioning requests whose callers stopped waiting until the server answers them or the connection
/// ends, and logs how each ended.
/// </summary>
/// <param name="logger">The logger of the controller.</param>
internal sealed class MatterCanceledCommissionings(ILogger logger)
{
    private int _runningCount;

    /// <summary>Gets whether a request whose caller stopped waiting still runs.</summary>
    public bool IsAnyRunning => Volatile.Read(ref _runningCount) > 0;

    /// <summary>Tracks a request whose caller stopped waiting.</summary>
    public void Track(Task<ulong> request)
    {
        Interlocked.Increment(ref _runningCount);
        _ = ObserveAsync(request);
    }

    private async Task ObserveAsync(Task<ulong> request)
    {
        try
        {
            var nodeId = await request;
            logger.LogInformation("Commissioning Matter node {NodeId} succeeded after its caller stopped waiting.", nodeId);
        }
        catch (MatterException exception)
        {
            MatterCommissioning.LogFailure(logger, exception);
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
        finally
        {
            Interlocked.Decrement(ref _runningCount);
        }
    }
}
