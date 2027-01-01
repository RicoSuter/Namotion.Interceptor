using Bunit;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Editors;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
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

    [Fact]
    public void WhenSubjectIsDetached_ThenItsConfigurationPropertiesGetFieldsWithTheirMetadata()
    {
        // Arrange
        var subject = new InjectedServiceSubject(TimeProvider.System);

        // Act
        var properties = ConfigurationPropertiesEditor.GetEditableProperties(subject);

        // Assert
        Assert.Equal([nameof(InjectedServiceSubject.Interval), nameof(InjectedServiceSubject.Password)], properties.Select(property => property.Name));
        Assert.Equal("Poll interval", properties[0].GetDisplayName());
        Assert.Equal(5, properties[0].GetValue());
        Assert.False(properties[0].TryGetConfigurationMetadata()!.IsSecret);
        Assert.True(properties[1].TryGetConfigurationMetadata()!.IsSecret);
    }

    [Fact]
    public void WhenDetachedSubjectIsEdited_ThenItStaysDetachedAndTheValuesAreApplied()
    {
        // Arrange
        var subject = new InjectedServiceSubject(TimeProvider.System);
        var properties = ConfigurationPropertiesEditor.GetEditableProperties(subject);

        // Act
        var errors = EditedPropertyValues.Apply([KeyValuePair.Create(properties[0], (object?)7)]);

        // Assert
        Assert.Empty(errors);
        Assert.Equal(7, subject.Interval);
        Assert.Null(subject.TryGetRegisteredSubject());
        Assert.Empty(((InterceptorSubjectContext)((IInterceptorSubject)subject).Context).FallbackContexts);
        Assert.Equal(0, subject.StartCount);
    }

    [Fact]
    public void WhenDetachedSubjectIsAttachedAfterItGotFields_ThenItIsRegisteredWithTheSameProperties()
    {
        // Arrange
        using var graph = new PersistenceTestGraph();
        var subject = new InjectedServiceSubject(TimeProvider.System);
        ConfigurationPropertiesEditor.GetEditableProperties(subject);
        ConfigurationPropertiesEditor.GetEditableProperties(subject);
        var untouchedSubject = new InjectedServiceSubject(TimeProvider.System);

        // Act
        ((IInterceptorSubject)subject).Context.AddFallbackContext(graph.Context);
        ((IInterceptorSubject)untouchedSubject).Context.AddFallbackContext(graph.Context);

        // Assert
        Assert.Equal(
            untouchedSubject.TryGetRegisteredSubject()!.Properties.Select(property => property.Name).Order(),
            subject.TryGetRegisteredSubject()!.Properties.Select(property => property.Name).Order());
        Assert.Equal(
            [nameof(InjectedServiceSubject.Interval), nameof(InjectedServiceSubject.Password)],
            subject.GetConfigurationProperties().Select(property => property.Name).Order());
    }
}
