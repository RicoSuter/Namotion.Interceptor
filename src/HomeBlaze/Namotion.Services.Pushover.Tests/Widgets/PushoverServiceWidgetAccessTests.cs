using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Services.Pushover.HomeBlaze;
using Namotion.Services.Pushover.Tests.Testing;
using Xunit;

namespace Namotion.Services.Pushover.Tests.Widgets;

/// <summary>
/// The widget leaves out the targets the viewer may not see.
/// </summary>
public sealed class PushoverServiceWidgetAccessTests : WidgetAccessTestBase
{
    [Fact]
    public void WhenATargetIsHidden_ThenTheWidgetDoesNotNameIt()
    {
        // Arrange
        var (service, _) = PushoverTestFactory.CreateService("Alice", "Bob");
        ((IInterceptorSubject)service).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithRegistry());
        Permissions.NotReadable.Add(service.Targets["Bob"]);

        // Act
        var rendered = Render<PushoverServiceWidget>(parameters => parameters.Add(widget => widget.Subject, service));

        // Assert
        Assert.Contains("Alice", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Bob", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenMembersAreNotReadable_ThenTheWidgetLeavesThemOut()
    {
        // Arrange
        var (service, _) = PushoverTestFactory.CreateService("Alice", "Bob");
        ((IInterceptorSubject)service).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithRegistry());
        Permissions.CannotRead.Add(Member(service, nameof(PushoverService.Status)));
        Permissions.CannotRead.Add(Member(service.Targets["Bob"], nameof(PushoverTarget.Title)));

        // Act
        var rendered = Render<PushoverServiceWidget>(parameters => parameters.Add(widget => widget.Subject, service));

        // Assert
        Assert.Empty(rendered.FindAll(".mud-chip"));
        Assert.Contains("Alice", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Bob", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheTargetsAreNotReadable_ThenTheWidgetDoesNotSayThatThereAreNone()
    {
        // Arrange
        var (service, _) = PushoverTestFactory.CreateService("Alice");
        ((IInterceptorSubject)service).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithRegistry());
        Permissions.CannotRead.Add(Member(service, nameof(PushoverService.Targets)));

        // Act
        var rendered = Render<PushoverServiceWidget>(parameters => parameters.Add(widget => widget.Subject, service));

        // Assert
        Assert.DoesNotContain("Alice", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("No targets configured", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenEveryTargetIsHidden_ThenTheWidgetShowsNoTargets()
    {
        // Arrange
        var (service, _) = PushoverTestFactory.CreateService("Alice");
        ((IInterceptorSubject)service).Context.AddFallbackContext(InterceptorSubjectContext.Create().WithRegistry());
        Permissions.NotReadable.Add(service.Targets["Alice"]);

        // Act
        var rendered = Render<PushoverServiceWidget>(parameters => parameters.Add(widget => widget.Subject, service));

        // Assert
        Assert.DoesNotContain("Alice", rendered.Markup, StringComparison.Ordinal);
        Assert.Contains("No targets configured", rendered.Markup, StringComparison.Ordinal);
    }
}
