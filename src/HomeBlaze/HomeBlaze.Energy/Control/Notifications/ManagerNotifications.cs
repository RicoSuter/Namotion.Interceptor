using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Configuration.Notifications;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Loads.Chargers;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.Energy.Control.Notifications;

/// <summary>
/// Tells the owner what happens while an energy manager controls the loads: of each kind and load at most one problem and one end in 24 hours, and
/// after that how often it has happened meanwhile. A problem that comes again in this time is only told when it lasts for 3 hours. What ends
/// within the usual time is not told, and its end only when the owner knows about the problem.
/// </summary>
/// <remarks>All of it runs on the thread of the control, which never waits for a recipient. A restart forgets what was told.</remarks>
internal sealed class ManagerNotifications : IDisposable
{
    // A car that was plugged in hours ago is no news.
    private static readonly TimeSpan MaximumSessionAge = TimeSpan.FromMinutes(30);

    // So that a device that fails again and again gives one message and not one per attempt.
    private static readonly TimeSpan SolvedTime = TimeSpan.FromMinutes(10);

    private readonly EnergyManager _manager;
    private readonly ILogger _logger;
    private readonly MessageSender _sender;
    private readonly long _startTimestamp;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<(IncidentKind Kind, string? LoadName), Incident> _incidents = [];
    private readonly Dictionary<(IncidentKind Kind, string? LoadName), MessageQuota> _quotas = [];

    // Whether a car is plugged in at each load, as far as it was last known.
    private readonly Dictionary<string, bool> _hasCar = new(StringComparer.Ordinal);
    private ControlWorker? _worker;

    /// <summary>
    /// Creates the notifications of a manager.
    /// </summary>
    public ManagerNotifications(EnergyManager manager, ILogger logger)
    {
        _manager = manager;
        _logger = logger;
        _sender = new MessageSender(manager, logger);
        _startTimestamp = manager.TimeProvider.GetTimestamp();
    }

    /// <inheritdoc cref="MessageSender.Completion"/>
    public Task Completion => _sender.Completion;

    /// <summary>
    /// Follows a control until the end.
    /// </summary>
    public void Follow(ControlWorker worker)
    {
        _worker = worker;
        worker.EventOccurred += Report;
        worker.StepCompleted += CompleteStep;
    }

    /// <summary>
    /// Ends it. Messages that are still on the way are canceled.
    /// </summary>
    public void Dispose()
    {
        if (_worker is { } worker)
        {
            worker.EventOccurred -= Report;
            worker.StepCompleted -= CompleteStep;
        }

        _stop.Cancel();
        _stop.Dispose();
    }

    /// <summary>
    /// Takes what has happened in a step. Never throws, because the control must go on without its messages.
    /// </summary>
    public void Report(ControlEvent controlEvent) => Run(() => Begin(controlEvent));

    /// <summary>
    /// Sends what is due after a step, when the state of the manager is published. Never throws.
    /// </summary>
    public void CompleteStep() => Run(FollowIncidents);

    private void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "The messages of the energy manager {Title} failed.", _manager.Title);
        }
    }

    private void Begin(ControlEvent controlEvent)
    {
        if (IncidentRules.FindKind(controlEvent.Kind) is not { } kind)
        {
            return;
        }

        if (kind == IncidentKind.Unplugged)
        {
            // An outage or a full disk does not end with the session.
            Remove(controlEvent.LoadName!, key => key is not (IncidentKind.Unreachable or IncidentKind.SavingFailed));
        }

        if (IsNews(kind, controlEvent.LoadName))
        {
            Add(kind, controlEvent.LoadName, controlEvent.Time, controlEvent.Message);
        }
    }

    private bool IsNews(IncidentKind kind, string? loadName) => kind switch
    {
        // Without a car before, the control has just begun and the car was already there.
        IncidentKind.PluggedIn => _hasCar.TryGetValue(loadName!, out var hadCar) && !hadCar,

        // The owner already knows why the car does not start.
        IncidentKind.DidNotStart => _incidents.GetValueOrDefault((IncidentKind.Refused, loadName)) is null or { EndMessage: not null },
        _ => true
    };

    private void FollowIncidents()
    {
        if (_manager.Control is ControlState.Off or ControlState.GivingBack)
        {
            foreach (var quota in _quotas.Values)
            {
                quota.OwesEnd = false;
            }

            // The owner has switched it off himself.
            _incidents.Clear();
            _hasCar.Clear();
            return;
        }

        FollowLoads();
        foreach (var incident in _incidents.Values.Where(incident => !incident.IsClosed).ToArray())
        {
            Follow(incident);
        }
    }

    private void FollowLoads()
    {
        var loads = _manager.Loads;
        foreach (var name in _incidents.Keys.Select(key => key.LoadName).OfType<string>().Where(name => !loads.ContainsKey(name)).ToArray())
        {
            Remove(name, _ => true);
        }

        var now = _manager.TimeProvider.GetUtcNow();

        foreach (var (name, load) in loads)
        {
            if (load?.IsPluggedIn is { } isPluggedIn)
            {
                _hasCar[name] = isPluggedIn;
            }

            if (load?.ControlReason == LoadReasonKind.LimitedByCircuit)
            {
                Add(IncidentKind.NoRoom, name, now);
            }

            if (_hasCar.GetValueOrDefault(name) && ChargerConnection.IsReachable(load, now) == false)
            {
                Add(IncidentKind.Unreachable, name, now);
            }
        }
    }

    private void Follow(Incident incident)
    {
        var now = GetTime();
        var load = incident.LoadName is { } name ? _manager.Loads.GetValueOrDefault(name) : null;
        Book(incident, now);
        if (incident.FollowSolution(IncidentRules.IsSolved(incident.Kind, _manager, load), now) >= SolvedTime)
        {
            End(incident, now);
        }
        else if (!incident.Message.IsDone
            && IncidentRules.IsOngoing(incident.Kind, _manager, load)
            && now - incident.StartedAt >= IncidentRules.GetDelay(incident.Kind))
        {
            Tell(incident, load, now);
        }
    }

    private void Tell(Incident incident, FlexibleLoadAdapter? load, TimeSpan now)
    {
        if (!_manager.NotifyAbout.HasFlag(IncidentRules.GetTopic(incident.Kind)))
        {
            return;
        }

        if (incident.Kind is IncidentKind.PluggedIn or IncidentKind.Unplugged)
        {
            TellSession(incident, load, now);
        }
        else
        {
            TellProblem(incident, load, now);
        }
    }

    private void TellSession(Incident incident, FlexibleLoadAdapter? load, TimeSpan now)
    {
        incident.IsClosed = now - incident.StartedAt > MaximumSessionAge;
        if (!incident.IsClosed && IncidentTexts.Create(incident, _manager, load) is { } text)
        {
            incident.Message.Send(now, () => SendAsync(incident, text));
        }
    }

    private void TellProblem(Incident incident, FlexibleLoadAdapter? load, TimeSpan now)
    {
        var quota = GetQuota(incident);
        if (!incident.IsCounted)
        {
            incident.IsCounted = true;
            quota.Add(incident.Time, now);

            // Nobody knows the day after whether it still holds.
            incident.IsClosed = incident.Kind is IncidentKind.LimitChanged or IncidentKind.DidNotStart && quota.IsUsed(now);
        }

        if (!quota.IsUsed(now) || IncidentRules.IsLongProblem(incident.Kind, now - incident.StartedAt))
        {
            var text = IncidentTexts.Create(incident, _manager, load) + DescribeCount(quota);
            incident.Message.Send(now, () => SendAsync(incident, text));
        }
    }

    private void End(Incident incident, TimeSpan now)
    {
        if (GetQuota(incident).OwesEnd && incident.EndMessage?.IsDone != true && IncidentTexts.CreateSolution(incident, _manager) is { } text)
        {
            incident.EndMessage ??= new Delivery();
            incident.EndMessage.Send(now, () => _sender.SendAsync(text, NotificationPriority.Low, _stop.Token));
            return;
        }

        if (incident.EndMessage is not null)
        {
            GetQuota(incident).OwesEnd = false;
        }

        _incidents.Remove((incident.Kind, incident.LoadName));
    }

    // Here and not when it is delivered, so that all of it stays on the thread of the control.
    private void Book(Incident incident, TimeSpan now)
    {
        if (incident is { Message.IsDone: true, IsBooked: false })
        {
            incident.IsBooked = true;
            GetQuota(incident).Use(incident.Time, now);
        }
    }

    private Task<bool> SendAsync(Incident incident, string text) => _sender.SendAsync(
        text,
        IncidentRules.GetTopic(incident.Kind) == NotificationTopics.Problems ? NotificationPriority.Normal : NotificationPriority.Low,
        _stop.Token);

    private string DescribeCount(MessageQuota quota) => quota.Count > 1
        ? $" This has happened {quota.Count} times since {LocalTime.FormatWithDay(quota.Since, _manager.TimeProvider)}."
        : string.Empty;

    private MessageQuota GetQuota(Incident incident)
    {
        var key = (incident.Kind, incident.LoadName);
        if (!_quotas.TryGetValue(key, out var quota))
        {
            _quotas[key] = quota = new MessageQuota();
        }

        return quota;
    }

    private void Remove(string loadName, Func<IncidentKind, bool> isRemoved)
    {
        foreach (var key in _incidents.Keys.Where(key => key.LoadName == loadName && isRemoved(key.Kind)).ToArray())
        {
            Book(_incidents[key], GetTime());
            _incidents.Remove(key);
        }
    }

    private void Add(IncidentKind kind, string? loadName, DateTimeOffset time, string? details = null)
    {
        // One that has ended begins again, also when its end could not be told yet.
        if (_incidents.GetValueOrDefault((kind, loadName)) is null or { EndMessage: not null })
        {
            _incidents[(kind, loadName)] = new Incident(kind, loadName, time, details, GetTime());
        }
    }

    private TimeSpan GetTime() => _manager.TimeProvider.GetElapsedTime(_startTimestamp);
}
