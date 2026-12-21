namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>The delays before the interview's next attempt after a failed one: 5 s per failed attempt, at most 30 s.</summary>
internal static class InterviewRetries
{
    /// <summary>Options whose response and callback timeouts differ from every retry delay, so that a timer wait finds the delay's timer.</summary>
    public static readonly ZWaveControllerOptions DistinctTimeouts = new() { ResponseTimeout = TimeSpan.FromSeconds(9), CallbackTimeout = TimeSpan.FromSeconds(40), SendDataAbortTimeout = TimeSpan.FromSeconds(33) };

    /// <summary>Advances the time through the delays after the first four failed attempts, each once its timer exists.</summary>
    public static async Task AdvanceThroughDelaysAsync(SimulatedController simulator)
    {
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var delay = TimeSpan.FromSeconds(Math.Min(30, attempt * 5));
            await simulator.Time.WaitForTimerAsync(delay);
            simulator.Time.Advance(delay);
        }
    }
}
