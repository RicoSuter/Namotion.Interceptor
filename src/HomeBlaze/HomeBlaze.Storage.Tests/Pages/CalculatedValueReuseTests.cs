using HomeBlaze.Components;
using HomeBlaze.Storage.Files;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using static HomeBlaze.Storage.Tests.Pages.CalculatedValuePages;

namespace HomeBlaze.Storage.Tests.Pages;

/// <summary>A value that other values use several times is calculated once in an evaluation and still follows its sources.</summary>
public class CalculatedValueReuseTests
{
    [Fact]
    public async Task WhenAValueIsUsedSeveralTimes_ThenEachEvaluationCalculatesItOnceAndKeepsNothing()
    {
        // Arrange: without reuse, a read of the last value would calculate the first one 3^7 times
        const int count = 8;
        var blocks = Enumerable.Range(2, count - 1).Select(index =>
            Calculate($"v{index}", $"max(v{index - 1}/Value, v{Math.Max(1, index - 2)}/Value, v{Math.Max(1, index - 3)}/Value)"));
        var page = await AddPageAsync(
            [$":: {Namespace}.TestCounter#counter Level=1", "::", "", Calculate("v1", "counter/Reading"), .. blocks]);
        var counter = Find<TestCounter>(page, "counter");
        var top = FindValue(page, $"v{count}");

        // Act
        var firstRead = CountReads(counter, () => Assert.Equal(1m, top.Value));
        var secondRead = CountReads(counter, () => Assert.Equal(1m, top.Value));
        var error = CountReads(counter, () => Assert.Null(top.GetError()));
        var write = CountReads(counter, () => counter.Level = 2);

        // Assert
        Assert.Equal(1, firstRead);
        Assert.Equal(1, secondRead);
        Assert.Equal(1, error);
        Assert.Equal(count + 1, write); // Each value and the reading itself
        Assert.Equal(2m, top.Value);
    }

    private static int CountReads(TestCounter counter, Action action)
    {
        var before = counter.GetReadCount();
        action();
        return counter.GetReadCount() - before;
    }

    [Fact]
    public async Task WhenASourceIsReachedOnlyThroughAReusedValue_ThenEveryChangeIsPublishedAlsoAfterABranchSwitch()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        var page = await fixture.AddPageAsync("page.md", string.Join("\n",
            Meters,
            Calculate("shared", "b/Power * 2"),
            Calculate("first", "shared/Value + 1"),
            Calculate("second", "(a/Temperature ?? shared/Value) + 1"),
            Calculate("top", "first/Value + second/Value")));
        var a = Find<TestMeter>(page, "a");
        var b = Find<TestMeter>(page, "b");
        a.Temperature = 5;

        var top = new List<object?>();
        var second = new List<object?>();
        using var topSubscription = Subscribe(fixture, FindValue(page, "top"), top);
        using var secondSubscription = Subscribe(fixture, FindValue(page, "second"), second);

        // Act
        b.Power = 100;
        a.Temperature = null;
        b.Power = 50;
        FindValue(page, "first").Expression = "a/Power";
        b.Power = 10;

        // Assert
        Assert.Equal([207m, 402m, 202m, 1301m, 1221m], top);
        Assert.Equal([201m, 101m, 21m], second);
    }

    [Fact]
    public async Task WhenAValueIsUsedDirectlyAndThroughAnotherSubject_ThenAChangeOfItsSourceReachesAll()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        var page = await fixture.AddPageAsync("page.md", string.Join("\n",
            Meters,
            Calculate("shared", "b/Power * 2"),
            Relay("relay", "shared/Value"),
            Calculate("both", "(relay/Output ?? 0) + shared/Value"),
            Calculate("top", "shared/Value + (relay/Output ?? 0) + both/Value")));
        var published = new List<object?>();
        using var subscription = Subscribe(fixture, FindValue(page, "top"), published);

        // Act
        Find<TestMeter>(page, "b").Power = 100;
        Find<TestRelay>(page, "relay").Path = "a/Power";
        Find<TestMeter>(page, "b").Power = 10;

        // Assert
        Assert.Equal([800m, 2800m, 2440m], published);
    }

    [Fact]
    public async Task WhenSeveralThreadsWriteTheSources_ThenEveryValueSettlesOnTheLastWrites()
    {
        // Arrange
        const int writes = 300;
        var fixture = await CreateFixtureAsync();
        var page = await fixture.AddPageAsync("page.md", string.Join("\n",
            Meters,
            Calculate("shared", "a/Power + b/Power"),
            Relay("relay", "shared/Value"),
            Calculate("left", "shared/Value + a/Flow"),
            Calculate("right", "(relay/Output ?? 0) + shared/Value + b/Flow"),
            Calculate("top", "left/Value + right/Value + shared/Value")));
        var a = Find<TestMeter>(page, "a");
        var b = Find<TestMeter>(page, "b");
        var published = new List<object?>();
        using var subscription = Subscribe(fixture, FindValue(page, "top"), published);

        // Act
        await Task.WhenAll(
            WriteAsync(value => a.Power = value),
            WriteAsync(value => b.Power = value),
            WriteAsync(value => a.Flow = value),
            WriteAsync(value => b.Flow = value));

        // Assert: four times the shared value and both flows
        Assert.Equal((4m * 2 + 2) * writes, published[^1]);
        Assert.Equal((4m * 2 + 2) * writes, FindValue(page, "top").Value);

        static Task WriteAsync(Action<int> write) => DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            for (var value = 1; value <= writes; value++)
            {
                write(value);
            }
        });
    }

    [Theory]
    [InlineData("(relay/Output ?? 0) + (x/Value ?? 100)")]
    [InlineData("(x/Value ?? 100) + (relay/Output ?? 0)")]
    public async Task WhenAValueOnACircleIsAlsoReadThroughTheOtherSubject_ThenItsResultThereIsNotReused(string expression)
    {
        // Act: read through the relay, the value finds the relay already reading and calculates its fallback
        var page = await AddPageAsync(
            Calculate("x", "relay/Output ?? 5"), Relay("relay", "x/Value"), Calculate("outside", expression));

        // Assert
        Assert.Null(FindValue(page, "x").Value);
        Assert.Equal(105m, FindValue(page, "outside").Value);
        Assert.Null(FindValue(page, "outside").GetError());
    }

    [Theory]
    [InlineData("(b/Value ?? 0) + (d/Value ?? 0)")]
    [InlineData("(d/Value ?? 0) + (b/Value ?? 0)")]
    [InlineData("(a/Value ?? 0) + (d/Value ?? 0)")]
    public async Task WhenValuesOfACircleUseEachOther_ThenNoneIsCalculatedWithTheMissingResultOfAnother(string expression)
    {
        // Act: d uses a, which is on the circle a, relay, b, and b uses d
        var page = await AddPageAsync(
            Relay("relay", "b/Value"),
            Calculate("a", "relay/Output"),
            Calculate("b", "(a/Value ?? 1) + (d/Value ?? 1)"),
            Calculate("d", "a/Value ?? 7"),
            Calculate("outside", expression));

        // Assert
        Assert.All(["a", "b", "d"], name =>
        {
            Assert.Null(FindValue(page, name).Value);
            Assert.StartsWith("Expression: circular: ", FindValue(page, name).GetError());
        });
        Assert.Equal(0m, FindValue(page, "outside").Value);
    }

    [Theory]
    [InlineData("(w/Value ?? 0) + (v/Value ?? 0)", 5, null)]
    [InlineData("(v/Value ?? 0) + (w/Value ?? 0)", 5, null)]
    [InlineData("(w/Value ?? 0) + (v/Value ?? 0)", 6, "Expression: uses more than 8 calculated values in a row")]
    [InlineData("(v/Value ?? 0) + (w/Value ?? 0)", 6, "Expression: uses more than 8 calculated values in a row")]
    public async Task WhenAReusedValueLeadsToARowThroughAnotherSubject_ThenTheLimitIsTheSameInEveryOrder(
        string expression, int count, string? expectedError)
    {
        // Arrange: the longest row is top, w, v and, through the relay, the values u
        var row = Enumerable.Range(2, count - 1).Select(index => Calculate($"u{index}", $"u{index - 1}/Value"));

        // Act
        var page = await AddPageAsync(
            [Calculate("u1", "1"), .. row, Relay("relay", $"u{count}/Value"),
                Calculate("v", "relay/Output"), Calculate("w", "v/Value"), Calculate("top", expression)]);

        // Assert
        Assert.Equal(expectedError, FindValue(page, "top").GetError());
        Assert.Equal(expectedError is null ? 2m : null, FindValue(page, "top").Value);
        Assert.Equal(1m, FindValue(page, "w").Value);
    }
}
