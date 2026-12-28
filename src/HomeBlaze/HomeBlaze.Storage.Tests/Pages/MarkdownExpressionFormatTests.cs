using System.Globalization;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Pages;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking.Recorder;
using Xunit;

namespace HomeBlaze.Storage.Tests.Pages;

public class MarkdownExpressionFormatTests
{
    private static readonly string Namespace = typeof(TestMeter).Namespace!;

    private static async Task<MarkdownFile> AddPageAsync(string text)
    {
        var fixture = await MarkdownPageFixture.CreateAsync();
        return await fixture.AddPageAsync("page.md", $$$"""
            :: {{{Namespace}}}.TestMeter#meter Power=1234.5 IsOn=true
            ::

            {{{text}}}
            """);
    }

    private static RenderExpression GetExpression(MarkdownFile page) =>
        page.Children.Values.OfType<RenderExpression>().Single();

    [Fact]
    public async Task WhenExpressionHasNoFormat_ThenTextIsTheDisplayValue()
    {
        // Arrange
        var page = await AddPageAsync("{{ meter/Power }}");

        // Act
        var text = GetExpression(page).GetText(null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("1.23 kW", text);
    }

    [Fact]
    public async Task WhenFormatIsDisplay_ThenTextIsTheDisplayValue()
    {
        // Arrange
        var page = await AddPageAsync("{{ meter/Power | display }}");

        // Act
        var text = GetExpression(page).GetText(null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("1.23 kW", text);
    }

    [Fact]
    public async Task WhenFormatIsRaw_ThenTextIsInvariant()
    {
        // Arrange
        var page = await AddPageAsync("{{ meter/Power | raw }}");
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("de-CH");
        try
        {
            // Act
            var text = GetExpression(page).GetText(null, FixedPermissions.Unrestricted);

            // Assert
            Assert.Equal("1234.5", text);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task WhenValueIsMissing_ThenTextIsEmptyForBothFormats()
    {
        // Arrange
        var displayPage = await AddPageAsync("{{ meter/Temperature }}");
        var rawPage = await AddPageAsync("{{ meter/Temperature | raw }}");

        // Act
        var display = GetExpression(displayPage).GetText(null, FixedPermissions.Unrestricted);
        var raw = GetExpression(rawPage).GetText(null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal(string.Empty, display);
        Assert.Equal(string.Empty, raw);
    }

    [Fact]
    public async Task WhenPathLeadsNowhere_ThenTextIsEmpty()
    {
        // Arrange
        var page = await AddPageAsync("{{ nothing/Power }}");

        // Act
        var text = GetExpression(page).GetText(null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal(string.Empty, text);
    }

    [Theory]
    [InlineData("{{ meter/Power }}")]
    [InlineData("{{ meter/Power | raw }}")]
    public async Task WhenTextIsReadWhileReadsAreRecorded_ThenThePropertyOfThePathIsRecorded(string text)
    {
        // Arrange
        var page = await AddPageAsync(text);
        var meter = ((IPathScope)page).TryGetNamedSubject("meter")!;
        var expression = GetExpression(page);
        var scope = ReadPropertyRecorder.Start();

        // Act
        expression.GetText(null, FixedPermissions.Unrestricted);
        var recorded = scope.GetPropertiesAndDispose();

        // Assert: this record is what makes the page render again when the value changes
        Assert.Contains(new PropertyReference(meter, nameof(TestMeter.Power)), recorded);
    }

    [Fact]
    public async Task WhenFormatIsUnknown_ThenExpressionCarriesTheError()
    {
        // Arrange
        var page = await AddPageAsync("{{ meter/Power | rounded }}");

        // Act
        var expression = GetExpression(page);

        // Assert
        Assert.Equal("Unknown pipe 'rounded'", expression.Error);
    }

    [Fact]
    public async Task WhenFormatChangesOnReload_ThenExpressionIsReplaced()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", $$$"""
            :: {{{Namespace}}}.TestMeter#meter Power=1234.5
            ::

            {{ meter/Power }}
            """);

        // Act
        await fixture.UpdatePageAsync(page, $$$"""
            :: {{{Namespace}}}.TestMeter#meter Power=1234.5
            ::

            {{ meter/Power | raw }}
            """);

        // Assert
        Assert.Equal("meter/Power | raw", GetExpression(page).Text);
    }

    [Theory]
    [InlineData("{{ round(meter/Power) }} W", "1235 W")]
    [InlineData("{{ round(meter/Power / 5) }} W", "247 W")]
    [InlineData("{{ round(meter/Power / 5) | unit:Watt }}", "247 W")]
    [InlineData("{{ meter/Power / 5 | unit:Watt }}", "246.9 W")]
    [InlineData("{{ max(0, meter/Power) | unit:Watt }}", "1.23 kW")]
    [InlineData("{{ meter/Power / 5 / 1000 }} kW", "0.25 kW")]
    [InlineData("{{ meter/Power * 2 | unit:Watt | raw }}", "2.47 kW")]
    [InlineData("{{ meter/Power * 2 | unit:Watt | display }}", "2.47 kW")]
    [InlineData("{{ round(0.514) | unit:Percent }}", "100%")]
    [InlineData("{{ round(0.514, 2) | unit:Percent }}", "51%")]
    [InlineData("{{ meter/Temperature | unit:DegreeCelsius }}", "")]
    [InlineData("{{ meter/IsOn | unit:Watt }}", "The pipe 'unit' needs a number")]
    [InlineData("{{ meter/Power | unit:Volt }}", "The value already has the unit Watt")]
    public async Task WhenExpressionRoundsOrGivesAUnit_ThenTheTextShowsIt(string text, string expected)
    {
        // Arrange
        var page = await AddPageAsync(text);

        // Act
        var evaluated = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal(expected, evaluated!.Split("::")[^1].Trim());
    }

    [Fact]
    public async Task WhenExpressionInATableEscapesTheSeparator_ThenTheFormatIsRead()
    {
        // Arrange
        var page = await AddPageAsync("""
            | Name | Power |
            | --- | --- |
            | Meter | {{ meter/Power \| raw }} |
            """);

        // Act
        var expression = GetExpression(page);
        var html = MarkdownPageFixture.Html(page.Children);

        // Assert
        Assert.Equal("1234.5", expression.GetText(null, FixedPermissions.Unrestricted));
        Assert.Contains("<table", html);
    }

    [Fact]
    public async Task WhenEvaluatedContentIsRead_ThenEachExpressionUsesItsFormat()
    {
        // Arrange
        var page = await AddPageAsync("A {{ meter/Power }} B {{ meter/Power | raw }} C {{ meter/Power | rounded }}");

        // Act
        var evaluated = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Contains("A 1.23 kW B 1234.5 C {{ meter/Power | rounded }}", evaluated);
    }

    [Theory]
    [InlineData("Is on: {{ meter/Power > 1000 }}", "Is on: Yes")]
    [InlineData("<div>{{ meter/Power &lt; 5000 }}</div>", "<div>Yes</div>")]
    [InlineData("<div>{{ meter/Power &gt; 5000 }}</div>", "<div>No</div>")]
    public async Task WhenEvaluatedContentHasAConditionInTextOrHtml_ThenItIsEvaluated(string text, string expected)
    {
        // Arrange
        var page = await AddPageAsync(text);

        // Act
        var evaluated = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.EndsWith(expected, evaluated!.TrimEnd());
    }

    [Theory]
    [InlineData("{{ meter/Power > 1000 }}", "Yes")]
    [InlineData("{{ meter/IsOn and meter/Power > 2000 }}", "No")]
    [InlineData("{{ meter/IsOn and meter/Power < 1000 }}", "No")]
    [InlineData("{{ meter/Missing > 1000 }}", "")]
    [InlineData("{{ meter/Power > 1000 | raw }}", "True")]
    public async Task WhenExpressionIsACondition_ThenTextIsYesNoOrEmpty(string text, string expected)
    {
        // Arrange
        var page = await AddPageAsync(text);

        // Act
        var result = GetExpression(page).GetText(null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task WhenConditionIsReadWhileReadsAreRecorded_ThenEveryPropertyItReadsIsRecorded()
    {
        // Arrange
        var page = await AddPageAsync("{{ meter/IsOn and meter/Power > 1000 }}");
        var meter = ((IPathScope)page).TryGetNamedSubject("meter")!;
        var expression = GetExpression(page);
        var scope = ReadPropertyRecorder.Start();

        // Act
        expression.GetText(null, FixedPermissions.Unrestricted);
        var recorded = scope.GetPropertiesAndDispose();

        // Assert: these records make the page render again when either value changes
        Assert.Contains(new PropertyReference(meter, nameof(TestMeter.IsOn)), recorded);
        Assert.Contains(new PropertyReference(meter, nameof(TestMeter.Power)), recorded);
    }
}
