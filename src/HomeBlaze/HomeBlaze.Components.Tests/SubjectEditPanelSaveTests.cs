using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Editors;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace HomeBlaze.Components.Tests;

// Owns the bUnit context, see CalculatedValueTests.
public class SubjectEditPanelSaveTests : IAsyncLifetime
{
    private readonly BunitContext _context = new();
    private readonly PersistenceTestGraph _graph = new();
    private readonly SnackbarRecorder _snackbar = new();

    public SubjectEditPanelSaveTests()
    {
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(SavedFileEditComponent)]);

        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddMudServices();
        _context.Services.AddSingleton<ISnackbar>(_snackbar.Snackbar);
        _context.Services.AddSingleton(new SubjectComponentRegistry(typeProvider));
        _context.Services.AddSingleton<IUserPermissions>(FixedPermissions.Unrestricted);
        _context.Services.AddSingleton(_graph.RootManager);
        _context.Services.AddSingleton(new SubjectPathResolver(_graph.Context, () => null));
        _context.Services.AddSingleton(Mock.Of<ISubjectEditService>());
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _context.DisposeAsync();
        _graph.Dispose();
    }

    [Fact]
    public async Task WhenTheSubjectIsReplacedWhileItIsSaved_ThenTheNewSubjectIsNotSaved()
    {
        // Arrange
        var file = new SavedFileSubject(_graph.Context);
        var panel = _context.Render<SubjectEditPanel>(parameters => parameters.Add(component => component.Subject, file));
        file.Saved = () => panel.Render(parameters => parameters.Add(component => component.Subject, _graph.Device));

        // Act
        var isSaved = await panel.InvokeAsync(() => panel.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(isSaved);
        Assert.Same(_graph.Device, panel.Instance.Subject);
        Assert.Empty(_graph.Store.WrittenSubjects);
        Assert.Equal(0, _graph.Device.ApplyCount);
        Assert.Equal(("Configuration saved.", Severity.Info), Assert.Single(_snackbar.Messages));
    }
}
