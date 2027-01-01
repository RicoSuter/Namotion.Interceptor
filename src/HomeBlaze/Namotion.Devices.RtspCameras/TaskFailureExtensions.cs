namespace Namotion.Devices.RtspCameras;

internal static class TaskFailureExtensions
{
    /// <summary>Keeps a failure from being reported as unobserved when all callers have left.</summary>
    public static void ObserveFailure(this Task task) => _ = task.ContinueWith(
        static failed => failed.Exception,
        CancellationToken.None,
        TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
        TaskScheduler.Default);
}
