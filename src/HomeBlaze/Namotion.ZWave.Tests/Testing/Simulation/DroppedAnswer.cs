using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;

namespace Namotion.ZWave.Tests.Testing.Simulation;

/// <summary>
/// Drops a node's first answer to a Get and records how many report timers the host had started by then, so that a test
/// advances the clock past exactly the report wait of the dropped Get. Assumes the default report timeout of 1 s.
/// </summary>
internal sealed class DroppedAnswer
{
    private static readonly TimeSpan ReportTimeout = TimeSpan.FromSeconds(1);

    private int _reportTimersBefore = -1;

    /// <summary>Answers <typeparamref name="TGet"/> with <paramref name="answer"/>, except the first time.</summary>
    public static DroppedAnswer Of<TGet>(SimulatedController simulator, SimulatedNode node, Func<TGet, IZWaveCommand?> answer)
        where TGet : class, IZWaveCommand<TGet>
    {
        var dropped = new DroppedAnswer();
        node.On<TGet>(get => Interlocked.CompareExchange(ref dropped._reportTimersBefore, CountReportTimers(simulator), -1) == -1 ? null : answer(get));
        return dropped;
    }

    // A Get whose report arrived before the host waited for it starts no report timer, so the timers of the earlier Gets
    // are counted when the node receives the dropped one: the host starts its timer only after that.
    public async Task AdvancePastReportTimeoutAsync(SimulatedController simulator)
    {
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref _reportTimersBefore) >= 0);
        await simulator.Time.WaitForTimerAsync(ReportTimeout, Volatile.Read(ref _reportTimersBefore) + 1);
        simulator.Time.Advance(ReportTimeout);
    }

    private static int CountReportTimers(SimulatedController simulator) =>
        simulator.Time.Timers.Count(timer => timer.DueTime == ReportTimeout);
}
