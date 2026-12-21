using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Runtime;
using HomeBlaze.Automation.Tests.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor;
using static HomeBlaze.Automation.Tests.Testing.RuleBuilder;

namespace HomeBlaze.Automation.Tests.Runtime;

public class PropertyTriggerEngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void WhenAChangeOfAnUnwatchedPropertyArrives_ThenATriggerActivatedLaterReadsTheCurrentValue()
    {
        // Arrange
        var graph = new TestGraph();
        var weather = new TestSensor();
        graph.Add("Weather", weather);
        weather.Gust = 3;
        var engine = new PropertyTriggerEngine(graph.Resolver, FixedPermissions.Unrestricted, new FakeTimeProvider(Now), NullLogger.Instance, () => "Storm", _ => { }, new GraphRoutes(automation: new TestSensor(), changes: new AutomationChangeReceiver(new AutomationInputQueue())));
        var rule = Compile("retract", On("Retract", When("/Weather/Gust > 8"), Invoke("/Blinds/Close")));
        var staleChange = new PropertyChangedInput(new PropertyReference(weather, nameof(TestSensor.Gust)), 9.0, 0, 0);

        // Act
        var changeRequests = engine.OnPropertyChanged([rule], staleChange);
        var applied = engine.Apply([staleChange]);
        rule.IsActivated = true;
        var activationRequests = engine.Activate([rule], [rule]);

        // Assert
        Assert.Empty(changeRequests);
        Assert.Empty(applied);
        Assert.Empty(activationRequests);
        Assert.Equal(TriggerPhase.Armed, rule.PropertyTriggers[0].State.Phase);
    }

    [Fact]
    public void WhenATriggerBecomesUnknownAndKnownAgain_ThenTheLogsNameTheAutomation()
    {
        // Arrange
        var graph = new TestGraph();
        var weather = new TestSensor();
        graph.Add("Weather", weather);
        var logger = new MessageLogger();
        var engine = new PropertyTriggerEngine(graph.Resolver, FixedPermissions.Unrestricted, new FakeTimeProvider(Now), logger, () => "Storm", _ => { }, new GraphRoutes(automation: new TestSensor(), changes: new AutomationChangeReceiver(new AutomationInputQueue())));
        var rule = Compile("retract", On("Retract", When("/Weather/Gust > 8"), Invoke("/Blinds/Close")));
        rule.IsActivated = true;

        // Act
        engine.Activate([rule], [rule]);
        engine.OnPropertyChanged([rule], new PropertyChangedInput(new PropertyReference(weather, nameof(TestSensor.Gust)), 3.0, 0, 0));

        // Assert
        Assert.Equal(
        [
            "The trigger 1 (/Weather/Gust > 8) of rule Retract in automation Storm is unknown, missing /Weather/Gust.",
            "The trigger 1 (/Weather/Gust > 8) of rule Retract in automation Storm is known again."
        ], logger.Messages.ToArray());
    }

    [Fact]
    public void WhenAGraphChangeChangesNoPropertyOfARule_ThenItsPendingTriggersKeepTheirOrderAndTheNextDueTimeStays()
    {
        // Arrange
        var graph = new TestGraph();
        var weather = new TestSensor { LastUpdated = Now };
        graph.Add("Weather", weather);
        var time = new FakeTimeProvider(Now);
        var engine = new PropertyTriggerEngine(graph.Resolver, FixedPermissions.Unrestricted, time, NullLogger.Instance, () => "Storm", _ => { }, new GraphRoutes(automation: new TestSensor(), changes: new AutomationChangeReceiver(new AutomationInputQueue())));
        var rule = Compile("storm", Create(
            "Storm", AutomationRuleMode.On, [When("/Weather/Gust > 8"), When("/Weather/Rain > 0")], [Invoke("/Blinds/Close")],
            "now - /Weather/LastUpdated > 20s"));
        rule.IsActivated = true;
        engine.Activate([rule], [rule]);
        weather.Rain = 1;
        engine.TrackPending([rule], engine.OnPropertyChanged([rule], new PropertyChangedInput(new PropertyReference(weather, nameof(TestSensor.Rain)), 1.0, 0, 0)));
        weather.Gust = 9;
        engine.TrackPending([rule], engine.OnPropertyChanged([rule], new PropertyChangedInput(new PropertyReference(weather, nameof(TestSensor.Gust)), 9.0, 0, 0)));
        time.Advance(TimeSpan.FromSeconds(30));
        var dueBefore = engine.GetNextDueAt([rule], time.GetUtcNow());

        // Act
        graph.Add("Holder", new TestSensorHolder());
        var requests = engine.OnGraphChanged([rule], evaluateAll: false);

        // Assert
        Assert.Empty(requests);
        Assert.Equal(Now.AddSeconds(20).AddTicks(1), dueBefore);
        Assert.Equal(dueBefore, engine.GetNextDueAt([rule], time.GetUtcNow()));
        Assert.Equal(
            [rule.PropertyTriggers[1], rule.PropertyTriggers[0]],
            engine.RequestPendingRuns([rule]).Select(request => request.Trigger).ToArray());
    }

    [Fact]
    public void WhenNothingIsDueOrReadByATrigger_ThenATickAReadersCheckAndTheNextDueTimeAllocateNothing()
    {
        // Arrange
        var graph = new TestGraph();
        var weather = new TestSensor();
        graph.Add("Weather", weather);
        var engine = new PropertyTriggerEngine(graph.Resolver, FixedPermissions.Unrestricted, new FakeTimeProvider(Now), NullLogger.Instance, () => "Storm", _ => { }, new GraphRoutes(automation: new TestSensor(), changes: new AutomationChangeReceiver(new AutomationInputQueue())));
        var rule = Compile("retract", On("Retract", When("/Weather/Gust > 8"), Invoke("/Blinds/Close")));
        rule.IsActivated = true;
        engine.Activate([rule], [rule]);
        IReadOnlyList<CompiledRule> rules = [rule];
        IReadOnlySet<PropertyReference> unread = new HashSet<PropertyReference> { new(weather, nameof(TestSensor.Rain)) };
        engine.OnTick(rules);
        engine.ObserveReaders(rules, unread);
        engine.GetNextDueAt(rules, Now);

        // Act
        var allocated = MeasureTickAllocations(engine, rules, unread);

        // Assert
        Assert.Equal(0, allocated);
    }

    // On a loaded runner, a one-time allocation of the runtime on the thread of the test can fall into a measurement. It
    // falls into one round, while an allocation of the engine falls into every round, so the rounds end with the first one
    // without any.
    private static long MeasureTickAllocations(PropertyTriggerEngine engine, IReadOnlyList<CompiledRule> rules, IReadOnlySet<PropertyReference> unread)
    {
        var allocated = long.MaxValue;
        for (var round = 0; round < 3 && allocated > 0; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var index = 0; index < 1000; index++)
            {
                engine.OnTick(rules);
                engine.ObserveReaders(rules, unread);
                engine.GetNextDueAt(rules, Now);
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        return allocated;
    }

    [Fact]
    public void WhenAGraphChangeLeavesTheWatchedPropertiesAsTheyWere_ThenTheWatchedSetIsNotPublishedAgain()
    {
        // Arrange
        var graph = new TestGraph();
        var weather = new TestSensor();
        graph.Add("Weather", weather);
        var published = new List<IReadOnlySet<PropertyReference>>();
        var engine = new PropertyTriggerEngine(graph.Resolver, FixedPermissions.Unrestricted, new FakeTimeProvider(Now), NullLogger.Instance, () => "Storm", published.Add, new GraphRoutes(automation: new TestSensor(), changes: new AutomationChangeReceiver(new AutomationInputQueue())));
        var rule = Compile("retract", On("Retract", When("/Weather/Gust > 8"), Invoke("/Blinds/Close")));
        rule.IsActivated = true;
        engine.Activate([rule], [rule]);

        // Act
        graph.Add("Holder", new TestSensorHolder());
        engine.OnGraphChanged([rule], evaluateAll: false);
        graph.Add("Garden", new TestSensor());
        engine.OnGraphChanged([rule], evaluateAll: true);

        // Assert
        var watched = Assert.Single(published);
        Assert.Equal([new PropertyReference(weather, nameof(TestSensor.Gust))], watched.ToArray());
    }
}
