using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Editors;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace HomeBlaze.Components.Tests;

public sealed class ConfigurationPropertiesEditorTests : BunitContext, IAsyncLifetime
{
    public ConfigurationPropertiesEditorTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton<IUserPermissions>(FixedPermissions.Unrestricted);
        Render<MudPopoverProvider>();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync() => await DisposeAsync();

    [Fact]
    public void WhenAConfigurationPropertyHoldsSubjects_ThenTheEditorHasNoFieldForIt()
    {
        // Arrange
        var subject = new SubjectHoldingSubject(SubjectContextFactory.Create(new ServiceCollection())) { Label = "Kitchen" };

        // Act
        var component = Render<ConfigurationPropertiesEditor>(parameters => parameters.Add(editor => editor.Subject, subject));

        // Assert
        var labels = component.FindComponents<MudTextField<string>>().Select(field => field.Instance.Label).ToList();
        Assert.Equal(["Label"], labels);
    }

    [Fact]
    public void WhenTheOnlyConfigurationPropertyHoldsSubjectsAndNoEditComponentIsRegistered_ThenTheSubjectHasNoEditDialog()
    {
        // Arrange
        var subject = new SubjectsOnlyHoldingSubject(SubjectContextFactory.Create(new ServiceCollection()));
        var registry = new SubjectComponentRegistry(new TypeProvider());

        // Act
        var hasEditDialog = registry.HasEditDialog(subject);

        // Assert
        Assert.False(hasEditDialog);
    }

    [Fact]
    public void WhenAConfigurationPropertyHoldsAValue_ThenTheSubjectHasAnEditDialogWithoutAnEditComponent()
    {
        // Arrange
        var subject = new SubjectHoldingSubject(SubjectContextFactory.Create(new ServiceCollection()));
        var registry = new SubjectComponentRegistry(new TypeProvider());

        // Act
        var hasEditDialog = registry.HasEditDialog(subject);

        // Assert
        Assert.True(hasEditDialog);
    }

    [Fact]
    public void WhenTheOnlyConfigurationPropertyIsASlot_ThenTheSubjectHasNoEditableProperties()
    {
        // Arrange
        var subject = new SlotOnlySubject(SubjectContextFactory.Create(new ServiceCollection()));

        // Act
        var hasEditableProperties = ConfigurationPropertiesEditor.HasEditableProperties(subject);

        // Assert
        Assert.False(hasEditableProperties);
    }

    [Fact]
    public void WhenTheOnlyConfigurationPropertyHasNoSetter_ThenTheSubjectHasNoEditableProperties()
    {
        // Arrange
        var subject = new InitOnlySubject(SubjectContextFactory.Create(new ServiceCollection()));

        // Act
        var hasEditableProperties = ConfigurationPropertiesEditor.HasEditableProperties(subject);

        // Assert
        Assert.False(hasEditableProperties);
    }

    [Fact]
    public void WhenSubjectHasNestedConfigurationSubject_ThenItGetsNoField()
    {
        // Arrange
        using var graph = new PersistenceTestGraph();

        // Act
        var properties = ConfigurationPropertiesEditor.GetEditableProperties(graph.Device);

        // Assert
        var names = properties.Select(property => property.Name).ToList();
        Assert.Contains(nameof(PersistedDevice.Speed), names);
        Assert.Contains(nameof(PersistedDevice.Mode), names);
        Assert.DoesNotContain(nameof(PersistedDevice.Settings), names);
    }
}
