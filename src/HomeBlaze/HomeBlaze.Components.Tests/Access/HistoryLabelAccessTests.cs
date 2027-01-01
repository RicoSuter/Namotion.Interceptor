using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Components;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>The button of a value label that shows the history, which the viewer is offered only while they may read the history.</summary>
public sealed class HistoryLabelAccessTests : WidgetAccessTestBase
{
    private readonly RegisteredSubjectProperty _property;

    public HistoryLabelAccessTests()
    {
        var card = new Card(InterceptorSubjectContext.Create().WithRegistry());
        _property = card.TryGetRegisteredSubject()!.TryGetProperty(nameof(Card.Title))!;
        Services.AddSingleton<IPropertyHistoryViewer>(new PermittedHistoryViewer(Permissions));
    }

    [Fact]
    public void WhenTheViewerLosesReadAccessToTheHistory_ThenTheLabelNoLongerOffersIt()
    {
        // Arrange
        var label = Render<HistoryLabel>(parameters => parameters
            .Add(component => component.Property, _property)
            .Add(component => component.Text, "Title"));
        Assert.Single(label.FindAll("[data-testid=history-label-button]"));

        // Act
        Permissions.CannotReadHistory.Add(_property);
        Permissions.RaiseChanged();

        // Assert
        label.WaitForAssertion(() => Assert.Empty(label.FindAll("[data-testid=history-label-button]")));
        Assert.Contains("Title", label.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheLabelIsDisposed_ThenItNoLongerListensForChanges()
    {
        // Arrange
        Render<HistoryLabel>(parameters => parameters
            .Add(component => component.Property, _property)
            .Add(component => component.Text, "Title"));
        Assert.NotEqual(0, Permissions.ChangedSubscriberCount);

        // Act
        await DisposeComponentsAsync();

        // Assert
        Assert.Equal(0, Permissions.ChangedSubscriberCount);
    }

    // A viewer that shows the history of every property whose history the viewer may read.
    private sealed class PermittedHistoryViewer(IUserPermissions permissions) : IPropertyHistoryViewer
    {
        public bool CanShow(RegisteredSubjectProperty property) => permissions.CanReadHistory(property);

        public Task ShowAsync(RegisteredSubjectProperty property, string displayName) => Task.CompletedTask;
    }
}
