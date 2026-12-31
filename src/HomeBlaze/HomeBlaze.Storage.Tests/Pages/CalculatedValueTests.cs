using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Authorization;
using HomeBlaze.Components;
using HomeBlaze.Services;
using HomeBlaze.Services.Display;
using HomeBlaze.Storage.Files;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Recorder;
using static HomeBlaze.Storage.Tests.Pages.CalculatedValuePages;

namespace HomeBlaze.Storage.Tests.Pages;

public class CalculatedValueTests
{
    private static string GetLastLine(MarkdownFile page) => page.ReadEvaluatedContent(FixedPermissions.Unrestricted)!.TrimEnd().Split('\n')[^1];

    [Theory]
    [InlineData("Sum {{ solar/Value }}", "Sum 1.5 kW")]
    [InlineData("Sum {{ solar/Value | raw }}", "Sum 1500")]
    [InlineData("<b title=\"{{ solar/Value | raw }}\">{{ solar/Value }}</b>", "<b title=\"1500\">1.5 kW</b>")]
    [InlineData("<svg><line stroke-width=\"{{ solar/Value | raw }}\"/></svg>", "<svg><line stroke-width=\"1500\"/></svg>")]
    [InlineData("Is {{ solar/Value > 1000 | map:show }}", "Is shown")]
    [InlineData("Is {{ solar/Value | map:busy }}", "Is busy")]
    [InlineData("Half {{ solar/Value / 2 }}", "Half 750")]
    public async Task WhenTheTextOfAPageUsesAValue_ThenItIsCalculated(string text, string expected)
    {
        // Arrange
        const string maps = """
            :: HomeBlaze.Components.ValueMap#show
            ::: Case Value=True Text="shown"
            ::

            :: HomeBlaze.Components.ValueMap#busy
            ::: Case When="value > 1000 and solar/Value > 1000" Text="busy"
            ::

            """;

        // Act
        var page = await AddPageAsync(Meters, Calculate("solar", "a/Power + (b/Power ?? 0)", "Unit=Watt"), maps, text);

        // Assert
        Assert.Equal(expected, GetLastLine(page));
    }

    [Fact]
    public async Task WhenTheTextIsReadWithSourcePaths_ThenAValueHasNoneBecauseNoReaderOutsideOfAPageFindsIt()
    {
        // Arrange
        var page = await AddPageAsync(Meters, Calculate("solar", "a/Power", "Unit=Watt"), "{{ solar/Value }} of {{ a/Power }}");

        // Act
        var text = page.ReadEvaluatedContent(FixedPermissions.Unrestricted, includeSourcePaths: true)!;

        // Assert
        Assert.EndsWith("1.2 kW of 1.2 kW (/page.md/a/Power)", text.TrimEnd());
    }

    [Fact]
    public async Task WhenTheTextOfAWidgetReadsAValueAsMemberOfItsSubject_ThenItIsCalculated()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        var page = await fixture.AddPageAsync("page.md", Meters + "\n" + Calculate("solar", "a/Power", "Unit=Watt"));
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var text = new WidgetText("Label", ExpressionUse.WidgetText)
            .Render("{{ subject/Value }}", resolver, page, "solar", null, FixedPermissions.Unrestricted, out _);

        // Assert
        Assert.Equal("1.2 kW", text);
    }

    [Fact]
    public async Task WhenAValueIsUsedBeforeItsBlockAndFromNestedBlocks_ThenItIsCalculated()
    {
        // Act
        var page = await AddPageAsync(
            "Before {{ total/Value }}",
            "",
            Calculate("total", "nested/Value * 2", "Unit=Watt"),
            Meters,
            ":: HomeBlaze.Components.Card Title=Outer",
            "::: HomeBlaze.Components.Card Title=Inner",
            $":::: {TypeName}#nested Expression=\"a/Power - b/Power\"",
            "::::",
            "Nested {{ total/Value }} and {{ nested/Value }}",
            ":::",
            "::");

        // Assert
        var text = page.ReadEvaluatedContent(FixedPermissions.Unrestricted)!;
        Assert.Contains("Before 1.8 kW", text);
        Assert.Contains("Nested 1.8 kW and 900", text);
    }

    [Theory]
    [InlineData("a/Power * 2", "Unit=Watt", "2.4 kW")]
    [InlineData("a/Power * 2", "", "2400")]
    [InlineData("a/Power", "", "1200")]
    [InlineData("a/Power", "Unit=Kilowatt", "1200 kW")]
    [InlineData("a/Power > 1000", "", "Yes")]
    [InlineData("a/Flow ?? 'none'", "", "0")]
    [InlineData("a/Temperature ?? 'none'", "", "none")]
    [InlineData("90m + 30m", "", "2 h")]
    [InlineData("a/Temperature + 1", "Unit=Watt", "–")]
    [InlineData("nothing/Power", "", "–")]
    public async Task WhenAValueIsReadByAWidget_ThenItsTextHasTheUnitOfTheValue(string expression, string arguments, string expected)
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        var page = await fixture.AddPageAsync("page.md", Meters + "\n" + Calculate("solar", expression, arguments));

        // Act
        var reading = ValueReader.Read(fixture.Services.GetRequiredService<SubjectPathResolver>(), page, "solar/Value", null, null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal(expected, reading.Text);
        Assert.Null(FindValue(page, "solar").GetError());
    }

    [Fact]
    public async Task WhenAValueIsADate_ThenItComparesAsADate()
    {
        // Act
        var page = await AddPageAsync(
            $":: {Namespace}.TestVault#vault", "::", "", Calculate("start", "vault/Started + 1h"), "Later {{ start/Value > '2026-01-01T00:30:00Z' }}");

        // Assert
        Assert.IsType<DateTimeOffset>(FindValue(page, "start").Value);
        Assert.Equal("Later Yes", GetLastLine(page));
    }

    [Fact]
    public async Task WhenAWidgetAppliesAMapToAValue_ThenTheCaseMatchesTheValue()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        var page = await fixture.AddPageAsync("page.md", string.Join("\n",
            Meters,
            Calculate("isbusy", "a/Power > 1000"),
            ":: HomeBlaze.Components.ValueMap#show",
            "::: Case Value=True Text=\"busy {{ value }}\"",
            "::"));

        // Act
        var reading = ValueReader.Read(fixture.Services.GetRequiredService<SubjectPathResolver>(), page, "isbusy/Value", "show", null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("busy Yes", reading.Text);
        Assert.Equal(true, reading.Value);
        Assert.Same(FindValue(page, "isbusy"), reading.Subject);
    }

    [Fact]
    public async Task WhenASourceChanges_ThenWhatDerivesFromTheValueIsPublishedAndARenderReadsTheSource()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        var page = await fixture.AddPageAsync("page.md", string.Join("\n",
            "Total {{ total/Value }}", "", Calculate("total", "solar/Value + 1"), Meters, Calculate("solar", "a/Power + b/Power"), Relay("reader", "total/Value")));
        var meter = Find<TestMeter>(page, "a");
        var total = FindValue(page, "total");
        var published = new List<object?>();
        using var subscription = Subscribe(fixture, Find<TestRelay>(page, "reader"), published);

        // Act
        meter.Power = 700;
        var scope = ReadPropertyRecorder.Start();
        var text = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);
        var recorded = scope.GetPropertiesAndDispose();

        // Assert
        Assert.Equal([1001m], published);
        Assert.Contains("Total 1001", text);
        Assert.Contains(new PropertyReference(meter, nameof(TestMeter.Power)), recorded);
        Assert.Contains(new PropertyReference(total, nameof(CalculatedValue.Unit)), recorded);
    }

    [Fact]
    public async Task WhenASourceAppearsLaterAndDisappears_ThenTheValueFollows()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        var page = await fixture.AddPageAsync("page.md", Relay("reader", "solar/Value") + "\n" + Calculate("solar", "../Meter/Power + 1") + "\nSum {{ solar/Value }}");
        var children = fixture.Storage.Children;
        var published = new List<object?>();
        using var subscription = Subscribe(fixture, Find<TestRelay>(page, "reader"), published);

        // Act
        fixture.Storage.Children = new Dictionary<string, IInterceptorSubject>(children) { ["Meter"] = new TestMeter { Power = 5 } };
        var added = GetLastLine(page);
        fixture.Storage.Children = children;
        var removed = GetLastLine(page);

        // Assert
        Assert.Equal([6m, null], published);
        Assert.Equal("Sum 6", added);
        Assert.Equal("Sum", removed.TrimEnd());
    }

    [Fact]
    public async Task WhenASourceIsMissingDuringARender_ThenAPropertyThatTheRenderReadChangesOnceItAppears()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        var page = await fixture.AddPageAsync("page.md", Calculate("solar", "../Meter/Power + 1") + "\nSum {{ solar/Value }}");
        var scope = ReadPropertyRecorder.Start();
        page.ReadEvaluatedContent(FixedPermissions.Unrestricted);
        var recorded = scope.GetPropertiesAndDispose().ToArray();
        var before = recorded.Select(property => property.Metadata.GetValue?.Invoke(property.Subject)).ToArray();

        // Act
        fixture.Storage.Children = new Dictionary<string, IInterceptorSubject>(fixture.Storage.Children) { ["Meter"] = new TestMeter { Power = 5 } };

        // Assert
        var after = recorded.Select(property => property.Metadata.GetValue?.Invoke(property.Subject)).ToArray();
        Assert.NotEqual(before, after);
    }

    [Fact]
    public async Task WhenAPageIsEdited_ThenTheExpressionTheUnitAndTheNameTakeEffect()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        const string text = "\nSum {{ solar/Value }}";
        var page = await fixture.AddPageAsync("page.md", Meters + text);
        var missing = GetLastLine(page);

        // Act
        await fixture.UpdatePageAsync(page, Meters + Calculate("solar", "a/Power") + text);
        var added = GetLastLine(page);
        await fixture.UpdatePageAsync(page, Meters + Calculate("solar", "b/Power") + text);
        var changedExpression = GetLastLine(page);
        await fixture.UpdatePageAsync(page, Meters + Calculate("solar", "b/Power", "Unit=Watt") + text);
        var changedUnit = GetLastLine(page);
        await fixture.UpdatePageAsync(page, Meters + Calculate("sun", "b/Power", "Unit=Watt") + text);
        var renamed = GetLastLine(page);
        await fixture.UpdatePageAsync(page, Meters + text);
        var removed = GetLastLine(page);

        // Assert
        Assert.Equal(["Sum", "Sum 1200", "Sum 300", "Sum 300 W", "Sum", "Sum"],
            new[] { missing, added, changedExpression, changedUnit, renamed, removed }.Select(line => line.TrimEnd()));
    }

    [Theory]
    [InlineData(null, "Needs an Expression: a calculation such as ../Meter/Power * 2")]
    [InlineData(" ", "Needs an Expression: a calculation such as ../Meter/Power * 2")]
    [InlineData("a/Power +", "Expression: expected a value after '+' at position 9")]
    [InlineData("a/Power | raw", "Expression: A calculated value takes no pipes")]
    [InlineData("a/Power | map:x", "Expression: A calculated value takes no pipes")]
    [InlineData("value * 2", "Expression: 'value' is not available in a calculated value")]
    [InlineData("a/Power + subject/Power", "Expression: 'subject' is not available in a calculated value")]
    [InlineData("a/Power", null)]
    public async Task WhenTheExpressionHasAMistake_ThenTheValueIsMissingAndTheErrorNamesTheArgument(string? expression, string? expected)
    {
        // Arrange
        var page = await AddPageAsync(Meters, Calculate("solar", "a/Power"));
        var value = FindValue(page, "solar");

        // Act
        value.Expression = expression;

        // Assert
        Assert.Equal(expected, value.GetError());
        Assert.Equal(expected is null ? 1200m : null, value.Value);
    }

    [Theory]
    [InlineData("x/Value + 1")]
    [InlineData("1 ?? x/Value")]
    public async Task WhenAValueUsesItself_ThenItIsMissingAndTheErrorNamesTheWay(string expression)
    {
        // Act
        var page = await AddPageAsync(Calculate("x", expression));

        // Assert
        Assert.Null(FindValue(page, "x").Value);
        Assert.Equal("Expression: circular: x -> x", FindValue(page, "x").GetError());
    }

    [Theory]
    [InlineData("y/Value + 1", "z/Value + 1", "x/Value + 1")]
    [InlineData("y/Value ?? 1", "5 ?? z/Value", "7 ?? x/Value")]
    public async Task WhenValuesUseEachOther_ThenEachIsMissingWithTheWayAndAValueOutsideHasNoError(string x, string y, string z)
    {
        // Act
        var page = await AddPageAsync(
            Calculate("x", x), Calculate("outside", "x/Value ?? 42"), Calculate("y", y), Calculate("z", z));

        // Assert
        Assert.All(["x", "y", "z"], name => Assert.Null(FindValue(page, name).Value));
        Assert.Equal("Expression: circular: x -> y -> z -> x", FindValue(page, "x").GetError());
        Assert.Equal("Expression: circular: y -> z -> x -> y", FindValue(page, "y").GetError());
        Assert.Equal("Expression: circular: z -> x -> y -> z", FindValue(page, "z").GetError());
        Assert.Equal(42m, FindValue(page, "outside").Value);
        Assert.Null(FindValue(page, "outside").GetError());
    }

    [Fact]
    public async Task WhenACircleIsOpened_ThenItsValuesAreCalculated()
    {
        // Arrange
        var page = await AddPageAsync(Calculate("x", "y/Value + 1"), Calculate("y", "x/Value + 1"));

        // Act
        FindValue(page, "y").Expression = "1";

        // Assert
        Assert.Equal(2m, FindValue(page, "x").Value);
        Assert.Null(FindValue(page, "x").GetError());
        Assert.Null(FindValue(page, "y").GetError());
    }

    [Fact]
    public async Task WhenACircleAppearsWhileAValueIsCalculated_ThenTheCalculationEnds()
    {
        // Arrange: reading the trigger adds the page that closes the circle, after the search for a circle
        var fixture = await CreateFixtureAsync();
        var trigger = new TestTrigger();
        fixture.Storage.Children = new Dictionary<string, IInterceptorSubject>(fixture.Storage.Children) { ["Trigger"] = trigger };
        var page = await fixture.AddPageAsync("page.md", Calculate("x", "../Trigger/Reading + (../Late/Value ?? 10)"));
        var value = FindValue(page, "x");
        var late = new CalculatedValue(fixture.Services.GetRequiredService<SubjectPathResolver>(), fixture.Services.GetRequiredService<AuthorizationService>()) { Expression = "/page.md/x/Value ?? 20" };
        trigger.OnRead = () =>
            fixture.Storage.Children = new Dictionary<string, IInterceptorSubject>(fixture.Storage.Children) { ["Late"] = late };

        // Act
        var whileItAppears = value.Value;
        trigger.OnRead = null;

        // Assert
        Assert.Equal(21m, whileItAppears);
        Assert.Null(value.Value);
        Assert.StartsWith("Expression: circular: ", value.GetError());
    }

    [Fact]
    public async Task WhenACircleOfOtherValuesAppearsWhileAValueIsCalculated_ThenTheCalculationEnds()
    {
        // Arrange: x uses y, and reading the trigger adds the page that leads from y back to y
        var fixture = await CreateFixtureAsync();
        var trigger = new TestTrigger();
        fixture.Storage.Children = new Dictionary<string, IInterceptorSubject>(fixture.Storage.Children) { ["Trigger"] = trigger };
        var page = await fixture.AddPageAsync("page.md", string.Join("\n",
            Calculate("x", "y/Value"), Calculate("y", "../Trigger/Reading + (../Late/Value ?? 10)")));
        var late = new CalculatedValue(fixture.Services.GetRequiredService<SubjectPathResolver>(), fixture.Services.GetRequiredService<AuthorizationService>()) { Expression = "/page.md/y/Value ?? 20" };
        trigger.OnRead = () =>
            fixture.Storage.Children = new Dictionary<string, IInterceptorSubject>(fixture.Storage.Children) { ["Late"] = late };

        // Act
        var whileItAppears = FindValue(page, "x").Value;

        // Assert
        Assert.Equal(21m, whileItAppears);
    }

    [Theory]
    [InlineData("x/Value/2", "1", null)]
    [InlineData("x/Value/Value", "1", null)]
    [InlineData("y/Value/2", "x/Value/2", null)]
    [InlineData("1 + (x/Value/Power ?? 0)", "1", 1)]
    public async Task WhenTheWayBackToAValueGoesThroughAValueInTheMiddleOfAPath_ThenTheCalculationEnds(string x, string y, int? expected)
    {
        // Arrange
        var page = await AddPageAsync(Calculate("x", x), Calculate("y", y));

        // Act
        var result = FindValue(page, "x").Value;
        _ = FindValue(page, "x").GetError();

        // Assert
        Assert.Equal((decimal?)expected, result);
    }

    [Fact]
    public async Task WhenTheWayBackToAValueGoesThroughAPropertyOfAnotherSubject_ThenTheCalculationEnds()
    {
        // Arrange
        var page = await AddPageAsync(Relay("relay", "x/Value"), Calculate("x", "(relay/Output ?? 0) + 1"));

        // Act
        var result = FindValue(page, "x").Value;

        // Assert - how often such a circle has added up depends on the reads of the property.
        Assert.IsType<decimal>(result);
    }

    private static readonly string Circles = string.Join("\n",
        Calculate("x", "x/Value ?? 5"),
        Calculate("p", "q/Value ?? 1"),
        Calculate("q", "p/Value ?? 1"),
        Calculate("fine", "p/Value ?? 3"));

    private static void AssertCircles(MarkdownFile page)
    {
        Assert.All(["x", "p", "q"], name =>
        {
            Assert.Null(FindValue(page, name).Value);
            Assert.StartsWith("Expression: circular: ", FindValue(page, name).GetError());
        });
        Assert.Equal(3m, FindValue(page, "fine").Value);
        Assert.Null(FindValue(page, "fine").GetError());
    }

    [Fact]
    public async Task WhenCirclesAreReadWhileTheirExpressionsChange_ThenTheResultIsAlwaysTheSame()
    {
        // Arrange
        var page = await AddPageAsync(Circles);

        // Act
        var readers = Enumerable.Range(0, 4).Select(_ => DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            for (var index = 0; index < 500; index++)
            {
                AssertCircles(page);
            }
        }));
        var writer = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            for (var index = 0; index < 50; index++)
            {
                FindValue(page, "p").Expression = $"q/Value ?? {index}";
                FindValue(page, "x").Expression = $"x/Value ?? {index}";
            }
        });

        // Assert
        await Task.WhenAll([.. readers, writer]);
    }

    [Fact]
    public async Task WhenMoreThan8ValuesUseEachOtherInARow_ThenTheValuesAboveAreMissingWithAnError()
    {
        // Arrange
        const int count = 200;
        var blocks = Enumerable.Range(2, count - 1).Select(index => Calculate($"v{index}", $"max(v{index - 1}/Value, v{Math.Max(1, index - 2)}/Value, v{Math.Max(1, index - 3)}/Value) + 1"));

        // Act
        var page = await AddPageAsync([Calculate("v1", "1"), .. blocks]);

        // Assert
        Assert.Equal(8m, FindValue(page, "v8").Value);
        Assert.Null(FindValue(page, "v8").GetError());
        Assert.All(["v9", "v10", $"v{count}"], name =>
        {
            Assert.Null(FindValue(page, name).Value);
            Assert.Equal("Expression: uses more than 8 calculated values in a row", FindValue(page, name).GetError());
        });
    }

    [Fact]
    public async Task WhenALongRowIsNotNeededRightNow_ThenItIsStillAnError()
    {
        // Arrange: with its sources, each value needs only every second value below it
        const int count = 40;
        var blocks = Enumerable.Range(3, count - 2).Select(index => Calculate($"v{index}", $"v{index - 2}/Value ?? v{index - 1}/Value"));
        var page = await AddPageAsync([Meters, Calculate("v1", "a/Temperature"), Calculate("v2", "v1/Value"), .. blocks]);
        var meter = Find<TestMeter>(page, "a");

        // Act
        var missing = GetErrors();
        meter.Temperature = 1;
        var present = GetErrors();

        // Assert
        Assert.Equal(missing, present);
        Assert.All(present[..8], Assert.Null);
        Assert.All(present[8..], error => Assert.Equal("Expression: uses more than 8 calculated values in a row", error));
        Assert.Equal(1m, FindValue(page, "v8").Value);
        Assert.Null(FindValue(page, "v9").Value);

        string?[] GetErrors() => [.. Enumerable.Range(1, count).Select(index => FindValue(page, $"v{index}").GetError())];
    }

    [Theory]
    [InlineData("v8/Value + y/Value")]
    [InlineData("y/Value + v8/Value")]
    public async Task WhenAValueIsOnACircleAndUsesALongRow_ThenTheErrorIsTheCircleAndAValueOutsideHasNone(string expression)
    {
        // Arrange
        var blocks = Enumerable.Range(2, 7).Select(index => Calculate($"v{index}", $"v{index - 1}/Value + 1"));

        // Act
        var page = await AddPageAsync(
            [Calculate("v1", "1"), .. blocks, Calculate("x", expression), Calculate("y", "x/Value"), Calculate("outside", "x/Value ?? 42")]);

        // Assert
        Assert.Equal("Expression: circular: x -> y -> x", FindValue(page, "x").GetError());
        Assert.Equal("Expression: circular: y -> x -> y", FindValue(page, "y").GetError());
        Assert.Equal(42m, FindValue(page, "outside").Value);
        Assert.Null(FindValue(page, "outside").GetError());
    }

    [Theory]
    [InlineData(8, "Expression: circular: c1 -> c8 -> c7 -> c6 -> c5 -> c4 -> c3 -> c2 -> c1", null)]
    [InlineData(9, "Expression: uses more than 8 calculated values in a row", "Expression: uses more than 8 calculated values in a row")]
    public async Task WhenACircleHasMoreThan8Values_ThenItIsALongRowForItsValuesAndForAValueOutside(
        int count, string expectedError, string? expectedErrorOutside)
    {
        // Act
        var blocks = Enumerable.Range(2, count - 1).Select(index => Calculate($"c{index}", $"c{index - 1}/Value"));
        var page = await AddPageAsync([Calculate("c1", $"c{count}/Value"), .. blocks, Calculate("outside", "c1/Value ?? 42")]);

        // Assert
        Assert.Equal(expectedError, FindValue(page, "c1").GetError());
        Assert.Equal(expectedErrorOutside, FindValue(page, "outside").GetError());
        Assert.Equal(expectedErrorOutside is null ? 42m : null, FindValue(page, "outside").Value);
    }

    [Fact]
    public async Task WhenTheGetterOfAnOperandThrows_ThenTheOperandIsMissingUntilItCanBeRead()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        var page = await fixture.AddPageAsync("page.md", string.Join("\n",
            $":: {Namespace}.TestThrowing#sensor IsFailing=true", "::", "", Calculate("safe", "sensor/Reading ?? 5"), Relay("reader", "safe/Value")));
        var value = FindValue(page, "safe");
        var published = new List<object?>();
        using var subscription = Subscribe(fixture, Find<TestRelay>(page, "reader"), published);

        // Act
        var whileThrowing = value.Value;
        Find<TestThrowing>(page, "sensor").IsFailing = false;

        // Assert
        Assert.Equal(5m, whileThrowing);
        Assert.Equal([1m], published);
        Assert.Null(value.GetError());
    }

    [Fact]
    public async Task WhenAValueHoldsASecretOrASubject_ThenItIsMissing()
    {
        // Act
        var page = await AddPageAsync(
            $":: {Namespace}.TestVault#vault",
            "::",
            "",
            Calculate("secret", "vault/Login"),
            Calculate("reference", "vault/Meter"),
            Calculate("isset", "vault/Meter != null"));

        // Assert
        Assert.Null(FindValue(page, "secret").Value);
        Assert.Null(FindValue(page, "reference").Value);
        Assert.Equal(true, FindValue(page, "isset").Value);
    }

    [Fact]
    public async Task WhenAValueIsOnAPage_ThenItsStateHasTheUnitAndOnlyARenderMayReadIt()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();

        // Act
        var page = await fixture.AddPageAsync("page.md", Meters + "\n" + Calculate("solar", "a/Power", "Unit=Watt"));

        // Assert
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();
        var property = FindValue(page, "solar").TryGetRegisteredProperty(nameof(CalculatedValue.Value))!;
        Assert.Equal(StateUnit.Watt, property.TryGetStateMetadata()!.Unit);
        Assert.True(property.IsReadable());
        Assert.False(property.IsExpressionReadable());
        Assert.Null(resolver.ResolveScopedValue("solar/Value", page, FixedPermissions.Unrestricted));
    }
}
