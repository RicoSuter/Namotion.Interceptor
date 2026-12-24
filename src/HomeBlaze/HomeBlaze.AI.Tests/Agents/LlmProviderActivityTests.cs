using HomeBlaze.AI.Agents;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class LlmProviderActivityTests
{
    [Fact]
    public void WhenHandlersAreAddedAndRemoved_ThenTheirCountIsPublished()
    {
        // Arrange
        var counts = new List<int>();
        var activity = new LlmProviderActivity(counts.Add, (_, _) => { });
        Action first = () => { };
        Action second = () => { };

        // Act
        activity.AddConfigurationChangedHandler(first);
        activity.AddConfigurationChangedHandler(second);
        activity.RemoveConfigurationChangedHandler(first);
        activity.RemoveConfigurationChangedHandler(first);
        activity.RemoveConfigurationChangedHandler(null);
        activity.AddConfigurationChangedHandler(null);
        activity.RemoveConfigurationChangedHandler(second);

        // Assert
        Assert.Equal([1, 2, 1, 0], counts);
    }

    [Fact]
    public void WhenRaised_ThenEachAddedHandlerRunsUntilItIsRemoved()
    {
        // Arrange
        var activity = new LlmProviderActivity(_ => { }, (_, _) => { });
        var calls = 0;
        Action handler = () => calls++;
        activity.AddConfigurationChangedHandler(handler);

        // Act
        activity.RaiseConfigurationChanged();
        activity.RemoveConfigurationChangedHandler(handler);
        activity.RaiseConfigurationChanged();

        // Assert
        Assert.Equal(1, calls);
    }

    [Fact]
    public void WhenUsageIsRecorded_ThenTheTotalsIncludeCacheTokensAndArePublished()
    {
        // Arrange
        (long Input, long Output) published = default;
        var activity = new LlmProviderActivity(_ => { }, (input, output) => published = (input, output));

        // Act
        activity.RecordUsage(new AgentUsage(100, 10, 20, 5));
        activity.RecordUsage(null);
        activity.RecordUsage(new AgentUsage(50, 7, 0, 0));

        // Assert
        Assert.Equal((175L, 17L), published);
    }

    [Fact]
    public void WhenUsageIsRecordedConcurrently_ThenTheLastPublishedTotalsHoldEveryCall()
    {
        // Arrange
        const int callCount = 8000;
        var publishedInput = new List<long>();
        long lastOutput = 0;
        var activity = new LlmProviderActivity(_ => { }, (input, output) =>
        {
            // The callbacks run under the lock of the activity, so the list needs no lock of its own.
            publishedInput.Add(input);
            lastOutput = output;
        });

        // Act
        Parallel.For(0, callCount, _ => activity.RecordUsage(new AgentUsage(3, 2, 0, 0)));

        // Assert
        Assert.Equal(callCount, publishedInput.Count);
        Assert.Equal(callCount * 3L, publishedInput[^1]);
        Assert.Equal(callCount * 2L, lastOutput);
        Assert.True(publishedInput.SequenceEqual(publishedInput.Order()), "The totals should be published in increasing order.");
    }

    [Fact]
    public void WhenHandlersAreAddedAndRemovedConcurrently_ThenTheLastPublishedCountIsTheNumberOfHandlers()
    {
        // Arrange
        const int handlerCount = 1000;
        var lastCount = -1;
        var activity = new LlmProviderActivity(count => lastCount = count, (_, _) => { });
        var handlers = Enumerable.Range(0, handlerCount).Select(_ => new Action(() => { })).ToArray();

        // Act: every handler is added, and every other one removed again.
        Parallel.For(0, handlerCount, index =>
        {
            activity.AddConfigurationChangedHandler(handlers[index]);
            if (index % 2 == 0)
            {
                activity.RemoveConfigurationChangedHandler(handlers[index]);
            }
        });

        // Assert
        Assert.Equal(handlerCount / 2, lastCount);
    }
}
