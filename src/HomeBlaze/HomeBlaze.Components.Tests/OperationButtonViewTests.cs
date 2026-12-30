using Bunit;
using HomeBlaze.Components.Components;
using HomeBlaze.Components.Tests.Models;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor.Services;
using Xunit;

namespace HomeBlaze.Components.Tests;

// Owns the bUnit context, see CalculatedValueTests.
public class OperationButtonViewTests : IAsyncLifetime
{
    private readonly BunitContext _context = new();

    public OperationButtonViewTests()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddMudServices();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _context.DisposeAsync();

    [Theory]
    [InlineData("Run", OperationButtonKind.Button, true)]
    [InlineData("Run", OperationButtonKind.Tile, true)]
    [InlineData("Show", OperationButtonKind.Button, false)]
    [InlineData("Show", OperationButtonKind.Tile, false)]
    public async Task WhenAnOperationRuns_ThenItsButtonIsBusyUnlessTheOperationHasItsOwnUserInterface(
        string operation, OperationButtonKind kind, bool isBusy)
    {
        // Arrange
        var subject = new HeldOperationSubject(ControlTestContext.Create());
        var view = _context.Render<OperationButtonView>(parameters => parameters
            .Add(button => button.Property, ControlTestContext.GetProperty(subject, operation))
            .Add(button => button.Kind, kind));

        // Act
        var click = view.Find("button").ClickAsync(new MouseEventArgs());

        // Assert
        Assert.Equal(isBusy, view.Find("button").HasAttribute("disabled"));
        Assert.Equal(isBusy, view.Find("button").HasAttribute("aria-busy"));
        Assert.Equal(isBusy, view.FindAll("[role=progressbar]").Count > 0);
        subject.Completion.SetResult();
        await click;
        Assert.False(view.Find("button").HasAttribute("disabled"));
    }
}
