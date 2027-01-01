using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Components.Editors;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Xunit;

namespace HomeBlaze.Components.Tests;

public sealed class ConfigurationPropertiesEditorTests : IDisposable
{
    private readonly PersistenceTestGraph _graph = new();

    [Fact]
    public void WhenSubjectHasNestedConfigurationSubject_ThenItGetsNoField()
    {
        // Act
        var properties = ConfigurationPropertiesEditor.GetEditableProperties(_graph.Device);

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
        var subject = new InjectedServiceSubject(TimeProvider.System);
        ConfigurationPropertiesEditor.GetEditableProperties(subject);
        ConfigurationPropertiesEditor.GetEditableProperties(subject);
        var untouchedSubject = new InjectedServiceSubject(TimeProvider.System);

        // Act
        ((IInterceptorSubject)subject).Context.AddFallbackContext(_graph.Context);
        ((IInterceptorSubject)untouchedSubject).Context.AddFallbackContext(_graph.Context);

        // Assert
        Assert.Equal(
            untouchedSubject.TryGetRegisteredSubject()!.Properties.Select(property => property.Name).Order(),
            subject.TryGetRegisteredSubject()!.Properties.Select(property => property.Name).Order());
        Assert.Equal(
            [nameof(InjectedServiceSubject.Interval), nameof(InjectedServiceSubject.Password)],
            subject.GetConfigurationProperties().Select(property => property.Name).Order());
    }

    public void Dispose() => _graph.Dispose();
}
