namespace Namotion.Devices.RtspCameras;

/// <summary>How long to wait after a failure before the camera is asked again.</summary>
internal static class RetryDelays
{
    /// <summary>The wait after a refused login, because some cameras lock an account after several of them.</summary>
    public static readonly TimeSpan RefusedLogin = TimeSpan.FromMinutes(1);

    private static readonly int[] Seconds = [1, 2, 4, 8, 15];

    /// <param name="isLoginRefused">Whether the camera refused the login.</param>
    /// <param name="failureCount">How many failures came before this one.</param>
    public static TimeSpan Get(bool isLoginRefused, int failureCount) =>
        isLoginRefused ? RefusedLogin : TimeSpan.FromSeconds(Seconds[Math.Min(failureCount, Seconds.Length - 1)]);
}
