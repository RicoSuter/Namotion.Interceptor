using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Site.Reading;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Testing.Live;

/// <summary>
/// A car at a charger of a <see cref="LiveHouse"/>.
/// </summary>
internal sealed class LiveCar(string name)
{
    public static readonly TimeSpan PollingInterval = TimeSpan.FromSeconds(90);

    // How long it takes until the car follows a command.
    private static readonly TimeSpan ReactionTime = TimeSpan.FromSeconds(10);

    // How long a poll waits for its answer, and how old the power is at its request.
    private static readonly TimeSpan ResponseTime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReportedAge = TimeSpan.FromSeconds(10);

    private readonly List<(TimeSpan Time, decimal Draw)> _draws = [];
    private readonly Queue<(TimeSpan At, decimal Setpoint)> _commands = new();
    private readonly Queue<(TimeSpan At, DateTimeOffset RequestedAt, decimal Draw)> _answers = new();
    private decimal _setpoint;

    public string Name { get; } = name;

    public ContinuousPowerModel PowerModel { get; init; } = AllocationScenario.ThreePhaseModel;

    public TimeSpan PollingOffset { get; init; }

    public PolledCharger Charger { get; } = new();

    public decimal Draw { get; private set; }

    public LoadCommand? LastCommand { get; private set; }

    /// <summary>The number of commands that were sent.</summary>
    public int CommandCount { get; private set; }

    public void Step(TimeSpan time)
    {
        while (_commands.TryPeek(out var command) && command.At <= time)
        {
            _setpoint = _commands.Dequeue().Setpoint;
        }

        Draw = _setpoint;
        _draws.Add((time, Draw));
    }

    /// <summary>Requests the state of the charger when it is time for it, and shows an answer that arrives now.</summary>
    public void Poll(TimeSpan time, DateTimeOffset now)
    {
        if (time == TimeSpan.Zero || (time >= PollingOffset && (time - PollingOffset).Ticks % PollingInterval.Ticks == 0))
        {
            _answers.Enqueue((time + ResponseTime, now, _draws.LastOrDefault(draw => draw.Time <= time - ReportedAge).Draw));
        }

        while (_answers.TryPeek(out var answer) && answer.At <= time)
        {
            Charger.ChargingPower = answer.Draw;
            Charger.LastUpdated = answer.RequestedAt;
            _answers.Dequeue();
        }
    }

    public void Send(LoadSetpoint setpoint, TimeSpan time, DateTimeOffset now)
    {
        if (setpoint != (LastCommand?.Setpoint ?? LoadSetpoint.Off))
        {
            CommandCount++;
            LastCommand = new LoadCommand(setpoint, now);
            _commands.Enqueue((time + ReactionTime, setpoint.Power));
        }
    }
}
