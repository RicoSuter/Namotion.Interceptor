using HomeBlaze.Services;
using HomeBlaze.Services.Display;
using Namotion.Interceptor;

namespace HomeBlaze.Components.Tests;

public class ValueMapTests
{
    // Conditions on the value need no graph; a path of a case leads nowhere here.
    private static readonly SubjectPathResolver Resolver = new(InterceptorSubjectContext.Create(), () => null);

    private static ValueMapCase? Find(ValueMap map, object? value) =>
        map.FindCase(new ValueBinding(null, value, null), Resolver);

    [Theory]
    [InlineData(6000, "high")]
    [InlineData(1500, "medium")]
    [InlineData(10, "low")]
    public void WhenCasesHaveConditionsOnTheValue_ThenTheFirstTrueOneMatches(int power, string expected)
    {
        // Arrange
        var map = new ValueMap
        {
            Cases =
            [
                new ValueMapCase { When = "value >= 5000", Text = "high" },
                new ValueMapCase { When = "value >= 1000", Text = "medium" },
                new ValueMapCase { Text = "low" }
            ]
        };

        // Act
        var matched = Find(map, (decimal)power);

        // Assert
        Assert.Equal(expected, matched?.Text);
    }

    [Theory]
    [InlineData("Charging", "slow")]
    [InlineData("Ready", null)]
    public void WhenCaseHasValueAndAnUnknownWhen_ThenOnlyTheCaseWithoutTheConditionMatches(string state, string? expected)
    {
        // Arrange
        var map = new ValueMap
        {
            Cases =
            [
                new ValueMapCase { Value = "Charging", When = "subject/ChargingPower > 5000", Text = "fast" },
                new ValueMapCase { Value = "charging", Text = "slow" }
            ]
        };

        // Act
        var matched = map.FindCase(new ValueBinding(null, state, null), Resolver);

        // Assert: without a subject, subject/ChargingPower is missing and the condition is unknown
        Assert.Equal(expected, matched?.Text);
    }

    [Theory]
    [InlineData("Charging", true, "fast")]
    [InlineData("Charging", false, "slow")]
    [InlineData("Ready", true, null)]
    public void WhenCaseHasValueAndWhen_ThenBothMustHold(string state, bool isFast, string? expected)
    {
        // Arrange: the condition reads the value only, so no graph is needed
        var map = new ValueMap
        {
            Cases =
            [
                new ValueMapCase { Value = "Charging", When = isFast ? "value == Charging" : "value == Fast", Text = "fast" },
                new ValueMapCase { Value = "charging", Text = "slow" }
            ]
        };

        // Act
        var matched = map.FindCase(new ValueBinding(null, state, null), Resolver);

        // Assert
        Assert.Equal(expected, matched?.Text);
    }

    [Fact]
    public void WhenValueIsMissing_ThenOnlyTheDefaultCaseMatches()
    {
        // Arrange
        var map = new ValueMap
        {
            Cases =
            [
                new ValueMapCase { Value = "True", Text = "on" },
                new ValueMapCase { When = "not value", Text = "off" },
                new ValueMapCase { Text = "unknown" }
            ]
        };

        // Act
        var matched = Find(map, null);

        // Assert
        Assert.Equal("unknown", matched?.Text);
    }

    [Fact]
    public void WhenCaseTextHasExpressions_ThenTheyShowTheValue()
    {
        // Arrange
        var map = new ValueMap { Cases = [new ValueMapCase { Text = "Power: {{ value }} ({{ value | raw }})" }] };
        var binding = new ValueBinding(null, 1234.567m, null);

        // Act
        var text = map.GetText(binding, Resolver, null);

        // Assert
        Assert.Equal("Power: 1234.57 (1234.567)", text);
    }

    [Fact]
    public void WhenCaseTextRoundsAValueAndGivesItAUnit_ThenTheTextShowsBoth()
    {
        // Arrange
        var map = new ValueMap { Cases = [new ValueMapCase { Text = "{{ round(value) | unit:Watt }}" }] };
        var binding = new ValueBinding(null, 242.56m, null);

        // Act
        var text = map.GetText(binding, Resolver, null);

        // Assert
        Assert.Equal("243 W", text);
    }

    [Fact]
    public void WhenCaseHasNoText_ThenTheMapGivesNoText()
    {
        // Arrange
        var map = new ValueMap { Cases = [new ValueMapCase { Value = "True", Color = "Success" }] };

        // Act
        var text = map.GetText(new ValueBinding(null, true, null), Resolver, null);

        // Assert
        Assert.Null(text);
    }

    [Theory]
    [InlineData("value >", null, "When: expected a value after '>' at position 7")]
    [InlineData("value | raw", null, "When: A condition takes no pipes")]
    [InlineData("value | unit:Watt", null, "When: A condition takes no pipes")]
    [InlineData("value/IsCharging", null, "When: 'value' has no members: write subject/... to read a property of its subject")]
    [InlineData("subject/", null, "When: expected a name after 'subject/'")]
    [InlineData("subject//IsCharging", null, "When: a path starts at the subject and cannot start with '/'")]
    [InlineData(null, "{{ value/Name }}", "Text: 'value' has no members: write subject/... to read a property of its subject")]
    [InlineData(null, "{{ value | rounded }}", "Text: Unknown pipe 'rounded'")]
    [InlineData(null, "{{ value | map:x }}", "Text: The pipe 'map' cannot be used in the text of a case")]
    [InlineData(null, "a {{ value", "Text: '{{' is not closed at position 2")]
    [InlineData("value > 1", "{{ subject/Power }} W", null)]
    public void WhenCaseHasAMistake_ThenItsErrorNamesTheArgument(string? when, string? text, string? expected)
    {
        // Arrange
        var valueCase = new ValueMapCase { When = when, Text = text };

        // Act
        var error = valueCase.GetExpressionError();

        // Assert
        Assert.Equal(expected, error);
    }

    [Fact]
    public void WhenConditionReadsAPathIntoTheValue_ThenTheMapErrorNamesTheCase()
    {
        // Arrange
        var map = new ValueMap { Cases = [new ValueMapCase { When = "value/IsCharging", Text = "charging" }] };

        // Act
        var error = map.GetError();

        // Assert
        Assert.Equal("Case 1, When: 'value' has no members: write subject/... to read a property of its subject", error);
    }

    [Fact]
    public void WhenConditionHasAMistake_ThenTheCaseMatchesNothing()
    {
        // Arrange
        var map = new ValueMap { Cases = [new ValueMapCase { When = "value >", Text = "broken" }, new ValueMapCase { Text = "other" }] };

        // Act
        var matched = Find(map, 5m);

        // Assert
        Assert.Equal("other", matched?.Text);
    }

    [Fact]
    public void WhenConditionIsEvaluatedAgain_ThenTheMatchAllocatesNothing()
    {
        // Arrange
        var map = new ValueMap
        {
            Cases = [new ValueMapCase { When = "value > 5000", Text = "high" }, new ValueMapCase { When = "value > 1000", Text = "medium" }]
        };
        var binding = new ValueBinding(null, true, null);
        map.FindCase(binding, Resolver);

        // Act
        var allocated = MeasureMatchAllocations(map, binding);

        // Assert
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void WhenNoCaseHasAValue_ThenTheMatchOfANumberAllocatesNothing()
    {
        // Arrange
        var map = new ValueMap
        {
            Cases = [new ValueMapCase { When = "value > 5000", Text = "high" }, new ValueMapCase { When = "value > 1000", Text = "medium" }]
        };
        var binding = new ValueBinding(null, 7400m, null);
        map.FindCase(binding, Resolver);

        // Act
        var allocated = MeasureMatchAllocations(map, binding);

        // Assert
        Assert.Equal(0, allocated);
    }

    // A GC from a parallel test can make the runtime rebuild a cache it trims or holds weakly, which allocates once in
    // whichever measurement it falls into; only an allocation in every round comes from the match.
    private static long MeasureMatchAllocations(ValueMap map, in ValueBinding binding)
    {
        var allocated = long.MaxValue;
        for (var round = 0; round < 3 && allocated > 0; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var iteration = 0; iteration < 100; iteration++)
            {
                map.FindCase(binding, Resolver);
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        return allocated;
    }
}
