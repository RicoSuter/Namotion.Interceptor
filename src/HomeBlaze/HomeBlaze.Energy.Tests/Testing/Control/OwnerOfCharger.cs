using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Tests.Testing.Graph;

namespace HomeBlaze.Energy.Tests.Testing.Control;

/// <summary>What the owner of a charger in a <see cref="RandomHouseRun"/> has done.</summary>
internal sealed class OwnerOfCharger
{
    private int _stepsWithCurrent;
    private int _stepsWithPauseInModeNormal;
    private int _stepsRunning;
    private bool _canBePausedByManager;

    /// <summary>The current that he has set last.</summary>
    public int Current { get; private set; } = 16;

    /// <summary>All currents that he has set since the charger was last given back. Any one can be the last that was certain.</summary>
    public HashSet<int> Currents { get; } = [16];

    public int HighestCurrent { get; private set; } = 16;

    /// <summary>Whether the last pause can be his.</summary>
    public bool HasPaused { get; set; }

    /// <summary>The energy in Wh that the car still wants.</summary>
    public decimal WantedEnergy { get; set; } = 20_000m;

    /// <summary>The last mode of the load.</summary>
    public FlexibleLoadMode Mode { get; set; } = FlexibleLoadMode.Optimize;

    public void SetCurrent(int current)
    {
        Current = current;
        _stepsWithCurrent = 0;
        Currents.Add(current);
        HighestCurrent = Math.Max(HighestCurrent, current);
    }

    /// <summary>
    /// Forgets the currents before the last one once the charger has run with it by itself for five minutes. Before that, its cloud can still show the one
    /// before, also twice, and a manager that takes over then cannot know better.
    /// </summary>
    public void Follow(bool isSteered, ChargerSituation situation)
    {
        _stepsWithCurrent = !isSteered && situation.Current == Current ? _stepsWithCurrent + 1 : 0;
        if (_stepsWithCurrent >= 10)
        {
            Currents.IntersectWith([Current]);
        }
    }

    /// <summary>
    /// Takes a command of a manager. Returns whether it has undone a pause that he made long ago and that mode Normal must keep.
    /// </summary>
    public bool IsPauseUndone(string command)
    {
        var isUndone = command == "Resume" && !_canBePausedByManager && _stepsWithPauseInModeNormal >= 40;
        if (command is "Pause" or "Resume")
        {
            NoteUnseenCommand();
        }

        return isUndone;
    }

    /// <summary>Notes that the manager has sent or only saved a pause or resume, such as before a crash. It cannot know its result yet.</summary>
    public void NoteUnseenCommand() => (_canBePausedByManager, _stepsRunning) = (true, 0);

    /// <summary>
    /// Notes how long he has paused the car in mode Normal. As long as the manager has not seen the car running after its last command, it cannot know whose
    /// pause it is.
    /// </summary>
    public void FollowPause(bool isPaused, bool isSeen)
    {
        _stepsRunning = isSeen && !isPaused ? _stepsRunning + 1 : 0;
        _canBePausedByManager &= _stepsRunning < 14;
        _stepsWithPauseInModeNormal = HasPaused && isPaused && Mode == FlexibleLoadMode.Normal ? _stepsWithPauseInModeNormal + 1 : 0;
    }

    public override string ToString() => $"{Current} A of {string.Join('/', Currents)}, paused {HasPaused}, mode {Mode}";
}
