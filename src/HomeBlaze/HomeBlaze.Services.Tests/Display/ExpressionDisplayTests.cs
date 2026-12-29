using HomeBlaze.Services.Display;
using Namotion.Interceptor.Expressions;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Services.Tests.Display;

public class ExpressionDisplayTests
{
    private static string? Check(string text, ExpressionUse use)
    {
        Assert.True(ParsedExpression.TryParse(text, ExpressionDisplay.PathSeparator, out var expression, out var error), error);
        return ExpressionDisplay.Check(expression, use);
    }

    [Theory]
    [InlineData("a/B", ExpressionUse.PageText, null)]
    [InlineData("a/B | raw | DISPLAY", ExpressionUse.PageText, null)]
    [InlineData("a/B | rounded", ExpressionUse.PageText, "Unknown pipe 'rounded'")]
    [InlineData("a/B | raw:2", ExpressionUse.PageText, "The pipe 'raw' takes no arguments")]
    [InlineData("value", ExpressionUse.PageText, "'value' is not available in the text of a page")]
    [InlineData("subject/Power > 1", ExpressionUse.PageText, "'subject' is not available in the text of a page")]
    [InlineData("subject/Power | raw", ExpressionUse.CaseText, null)]
    [InlineData("a/B | map:onoff", ExpressionUse.PageText, null)]
    [InlineData("a/B ?? 0", ExpressionUse.CalculatedValue, null)]
    [InlineData("a/B | raw", ExpressionUse.CalculatedValue, "A calculated value takes no pipes")]
    [InlineData("a/B + value", ExpressionUse.CalculatedValue, "'value' is not available in a calculated value")]
    [InlineData("a/B > 1 | map:onoff | raw", ExpressionUse.PageText, null)]
    [InlineData("a/B | map", ExpressionUse.PageText, "The pipe 'map' takes the name of a value map, such as map:wallbox")]
    [InlineData("a/B | map:x:y", ExpressionUse.PageText, "The pipe 'map' takes the name of a value map, such as map:wallbox")]
    [InlineData("value > 1000 and subject/IsCharging", ExpressionUse.CaseCondition, null)]
    [InlineData("value | raw", ExpressionUse.CaseCondition, "A condition takes no pipes")]
    [InlineData("subject/ChargingPower | map:wallbox | raw", ExpressionUse.WidgetText, null)]
    [InlineData("value > 1000", ExpressionUse.WidgetText, null)]
    [InlineData("value | rounded", ExpressionUse.WidgetText, "Unknown pipe 'rounded'")]
    [InlineData("a/B | map", ExpressionUse.WidgetText, "The pipe 'map' takes the name of a value map, such as map:wallbox")]
    [InlineData("a/B | map:onoff", ExpressionUse.WidgetTextWithoutPath, null)]
    [InlineData("subject/Name", ExpressionUse.WidgetTextWithoutPath, "'subject' is not available in a widget without a Path")]
    [InlineData("a/B == value", ExpressionUse.WidgetTextWithoutPath, "'value' is not available in a widget without a Path")]
    [InlineData("a/B == value/X", ExpressionUse.WidgetTextWithoutPath, "'value' is not available in a widget without a Path")]
    [InlineData("a/B | raw | map:x", ExpressionUse.PageText, "The pipe 'map' must be the first pipe")]
    [InlineData("a/B | display | map:x", ExpressionUse.PageText, "The pipe 'map' must be the first pipe")]
    [InlineData("a/B | map:x | map:y", ExpressionUse.PageText, "The pipe 'map' must be the first pipe")]
    [InlineData("value | map:x", ExpressionUse.CaseText, "The pipe 'map' cannot be used in the text of a case")]
    [InlineData("value | raw | map:x", ExpressionUse.CaseText, "The pipe 'map' cannot be used in the text of a case")]
    [InlineData("value/IsCharging", ExpressionUse.CaseCondition, "'value' has no members: write subject/... to read a property of its subject")]
    [InlineData("subject/A and value[0] == 1", ExpressionUse.CaseCondition, "'value' has no members: write subject/... to read a property of its subject")]
    [InlineData("value/IsCharging | raw", ExpressionUse.CaseText, "'value' has no members: write subject/... to read a property of its subject")]
    [InlineData("subject/", ExpressionUse.CaseCondition, "expected a name after 'subject/'")]
    [InlineData("subject/ == 1", ExpressionUse.CaseCondition, "expected a name after 'subject/'")]
    [InlineData("subject/ | raw", ExpressionUse.CaseText, "expected a name after 'subject/'")]
    [InlineData("subject//X", ExpressionUse.CaseCondition, "a path starts at the subject and cannot start with '/'")]
    [InlineData("subject//X | raw", ExpressionUse.CaseText, "a path starts at the subject and cannot start with '/'")]
    [InlineData("subject/Power.Max > value", ExpressionUse.CaseCondition, null)]
    [InlineData("subject/Maximum < value", ExpressionUse.CaseCondition, null)]
    [InlineData("subject > 1 and value", ExpressionUse.CaseCondition, null)]
    [InlineData("a/B + 1 | unit:Watt", ExpressionUse.PageText, null)]
    [InlineData("a/B | UNIT:kilowattHour | raw | display", ExpressionUse.PageText, null)]
    [InlineData("value | unit:Percent", ExpressionUse.CaseText, null)]
    [InlineData("value | unit:Currency", ExpressionUse.WidgetText, null)]
    [InlineData("a/B | unit:Watt", ExpressionUse.WidgetTextWithoutPath, null)]
    [InlineData("value | unit:Watt", ExpressionUse.CaseCondition, "A condition takes no pipes")]
    [InlineData("a/B | unit", ExpressionUse.PageText, "The pipe 'unit' takes the name of a unit, such as unit:Watt")]
    [InlineData("a/B | unit:Watt:2", ExpressionUse.PageText, "The pipe 'unit' takes the name of a unit, such as unit:Watt")]
    [InlineData("a/B | unit:kW", ExpressionUse.PageText, "Unknown unit 'kW': write Kilowatt")]
    [InlineData("a/B | unit:W", ExpressionUse.PageText, "Unknown unit 'W': write Watt")]
    [InlineData("a/B | unit:°C", ExpressionUse.PageText, "Unknown unit '°C': write DegreeCelsius")]
    [InlineData("a/B | unit:%", ExpressionUse.PageText, "Unknown unit '%': write Percent")]
    [InlineData("a/B | unit:m/s", ExpressionUse.PageText, "Unknown unit 'm/s': write MeterPerSecond")]
    [InlineData("a/B | unit:KW", ExpressionUse.PageText, "Unknown unit 'KW': write the name of a unit, such as Watt")]
    [InlineData("a/B | unit:hex", ExpressionUse.PageText, "Unknown unit 'hex': write the name of a unit, such as Watt")]
    [InlineData("a/B | unit:3", ExpressionUse.PageText, "Unknown unit '3': write the name of a unit, such as Watt")]
    [InlineData("a/B | unit:'Watt, Volt'", ExpressionUse.PageText, "Unknown unit 'Watt, Volt': write the name of a unit, such as Watt")]
    [InlineData("a/B | unit:Default", ExpressionUse.PageText, "Unknown unit 'Default': write the name of a unit, such as Watt")]
    [InlineData("a/B | unit:hexcolor", ExpressionUse.PageText, "'hexcolor' is not a unit of a number")]
    [InlineData("a/B | raw | unit:Watt", ExpressionUse.PageText, "The pipe 'unit' must be the first pipe")]
    [InlineData("a/B | map:x | unit:Watt", ExpressionUse.PageText, "The pipe 'unit' must be the first pipe")]
    [InlineData("a/B | unit:Watt | map:x", ExpressionUse.PageText, "The pipe 'map' must be the first pipe")]
    public void WhenExpressionIsChecked_ThenItsPipesAndVariablesMustFitWhereItStands(string text, ExpressionUse use, string? expected)
    {
        // Act
        var error = Check(text, use);

        // Assert
        Assert.Equal(expected, error);
    }

    [Fact]
    public void WhenResultHasNoPropertyOrIsMissingOrText_ThenTextIsYesNoEmptyOrAsItIs()
    {
        // Act
        var yes = ExpressionDisplay.ToText(ExpressionValue.FromBoolean(true), null);
        var missing = ExpressionDisplay.ToText(ExpressionValue.Missing, null);
        var text = ExpressionDisplay.ToText(ExpressionValue.FromText("as is"), null);

        // Assert
        Assert.Equal("Yes", yes);
        Assert.Equal(string.Empty, missing);
        Assert.Equal("as is", text);
    }

    [Fact]
    public void WhenRawIsApplied_ThenTheValueIsWrittenInvariant()
    {
        // Act
        var raw = ExpressionDisplay.ApplyFormat("raw", ExpressionValue.FromValue(1234.5m), null);
        var display = ExpressionDisplay.ApplyFormat("display", ExpressionValue.FromValue(true), null);

        // Assert
        Assert.True(raw.IsText);
        Assert.Equal("1234.5", raw.Value);
        Assert.Equal("Yes", display.Value);
    }

    public static TheoryData<object?, string, string> UnitRows => new()
    {
        { 242.56, "Watt", "242.56 W" },
        { 1023.6m, "watt", "1.02 kW" },
        { 1225.0, "Watt", "1.23 kW" },
        { 500, "WattHour", "500 Wh" },
        { 0.51f, "Percent", "51%" },
        { 21.5, "DegreeCelsius", "21.5°C" },
        { 12.5m, "Currency", $"{12.5m:C}" },
        { 0.125, "Currency", $"{0.125m:C}" },
        { double.NaN, "Currency", "NaN" },
        { double.NaN, "Watt", "NaN" },
        { null, "Watt", "" },
        { "5", "Watt", "The pipe 'unit' needs a number" },
        { true, "Watt", "The pipe 'unit' needs a number" },
        { DayOfWeek.Monday, "Watt", "The pipe 'unit' needs a number" },
        { TimeSpan.FromHours(1), "Hour", "The pipe 'unit' needs a number" }
    };

    [Theory]
    [MemberData(nameof(UnitRows))]
    public void WhenAUnitIsApplied_ThenANumberIsShownInIt(object? value, string unit, string expected)
    {
        // Act
        var result = ExpressionDisplay.ApplyUnit(unit, ExpressionValue.FromValue(value));

        // Assert
        Assert.True(result.IsText);
        Assert.Equal(expected, result.Value);
    }

    [Theory]
    [InlineData(nameof(DisplayTestSubject.Ratio), "Percent", "50%")]
    [InlineData(nameof(DisplayTestSubject.Ratio), "Watt", "The value already has the unit Percent")]
    [InlineData(nameof(DisplayTestSubject.Rate), "Watt", "0.5 W")]
    public void WhenAUnitIsAppliedToAProperty_ThenItMustNotHaveAnotherUnit(string propertyName, string unit, string expected)
    {
        // Arrange
        var subject = new DisplayTestSubject(StateUnitExtensionsTests.CreateContext());
        var property = subject.TryGetRegisteredSubject()!.TryGetProperty(propertyName)!;

        // Act
        var result = ExpressionDisplay.ApplyUnit(unit, ExpressionValue.FromProperty(property, 0.5));

        // Assert
        Assert.Equal(expected, result.Value);
    }

    [Fact]
    public void WhenThePreviewedValueThrowsWhenItIsShown_ThenThePreviewSaysWhyInsteadOfThrowing()
    {
        // Act
        var preview = ExpressionDisplay.ToPreview(() => ExpressionValue.FromValue(new UnshowableValue()), timeZone: null);

        // Assert
        Assert.Null(preview.Result);
        Assert.Null(preview.Value);
        Assert.Equal("cannot be read: The value is corrupt", preview.Text);
    }

    [Fact]
    public void WhenThePreviewedValueIsABoolean_ThenItIsTheResult()
    {
        // Act
        var preview = ExpressionDisplay.ToPreview(() => ExpressionValue.FromBoolean(true), timeZone: null);

        // Assert
        Assert.True(preview.Result);
        Assert.Equal(true, preview.Value);
    }

    private sealed class UnshowableValue
    {
        public override string ToString() => throw new InvalidOperationException("The value is corrupt");
    }
}
