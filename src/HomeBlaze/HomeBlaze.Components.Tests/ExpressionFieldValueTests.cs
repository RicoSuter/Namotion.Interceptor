using Bunit;
using HomeBlaze.Components.Abstractions.Expressions;
using HomeBlaze.Components.Inputs;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Xunit;

namespace HomeBlaze.Components.Tests;

public class ExpressionFieldValueTests : BunitContext
{
    public ExpressionFieldValueTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton(TimeProvider.System);
        Services.AddScoped<PreviewTicker>();
    }

    [Fact]
    public void WhenTheFieldEditsAValue_ThenItShowsTheTextOfTheResultAndNoSimpleRows()
    {
        // Act
        var field = Render<ExpressionField>(parameters => parameters
            .Add(field => field.Kind, ExpressionFieldKind.Value)
            .Add(field => field.Value, "1 + 1")
            .Add(field => field.TestId, "field")
            .Add(field => field.Preview, (Func<string, Func<ExpressionPreview>?>)(_ => () => new ExpressionPreview(null, 2m, "2"))));

        // Assert
        Assert.Empty(field.FindAll("[data-testid=field-simple]"));
        Assert.Equal("Result now: 2", field.Find("[data-testid=field-result]").TextContent.Trim());
    }

    [Fact]
    public void WhenTextIsTypedIntoAValueField_ThenTheNewTextIsReported()
    {
        // Arrange
        string? reported = null;
        var field = Render<ExpressionField>(parameters => parameters
            .Add(field => field.Kind, ExpressionFieldKind.Value)
            .Add(field => field.TestId, "field")
            .Add(field => field.ValueChanged, (string? text) => reported = text));

        // Act
        field.Find("[data-testid=field-text]").Input("3 * 4");

        // Assert
        Assert.Equal("3 * 4", reported);
    }

    [Theory]
    [InlineData("1 +", "Own error")]
    [InlineData("1 + 1", "Host error")]
    public void WhenTheHostGivesAnError_ThenTheFieldShowsItWhileItFindsNoErrorOfItsOwn(string text, string expected)
    {
        // Act
        var field = Render<ExpressionField>(parameters => parameters
            .Add(field => field.Kind, ExpressionFieldKind.Value)
            .Add(field => field.Value, text)
            .Add(field => field.TestId, "field")
            .Add(field => field.Validate, (Func<string, string?>)(value => value.EndsWith('+') ? "Own error" : null))
            .Add(field => field.ErrorText, "Host error"));

        // Assert
        Assert.Equal(expected, field.Find("[data-testid=field-error]").TextContent.Trim());
    }
}
