using Bunit;
using HomeBlaze.Components;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Dialogs;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Storage.Components.Tests;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Blazor;

namespace HomeBlaze.Host.Tests.Access;

/// <summary>
/// A widget whose subject is not registered yet, as right after a replacement, renders once the subject is registered and
/// shown to the viewer, as the application tracks the reads of every render.
/// </summary>
public sealed class WidgetRegistrationTests : WidgetAccessTestBase
{
    private PageTestGraph _graph = null!;

    public WidgetRegistrationTests()
    {
        Services.AddBlazorSubjectTracking(options => options.ThrottleMilliseconds = 0);
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        Services.AddSingleton(new SubjectComponentRegistry(new TypeProvider().AddAssembly(typeof(Widget).Assembly)));
        Services.AddScoped<ISubjectEditService, SubjectEditService>();
        Services.AddSingleton(TimeProvider.System);
    }

    public override async Task InitializeAsync()
    {
        _graph = await PageTestGraph.CreateAsync("Some text.");
        var rootManager = _graph.Services.GetRequiredService<RootManager>();
        rootManager.Root = _graph.Storage;
        Services.AddSingleton(rootManager);
        Services.AddSingleton(_graph.Services.GetRequiredService<SubjectPathResolver>());

        // After the last service: the tracking of the reads of a render asks whether the renderer is interactive.
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    [Fact]
    public void WhenTheSubjectOfAWidgetIsRegisteredAfterItRendered_ThenTheWidgetRenders()
    {
        // Arrange
        var card = new Card { Title = "Kitchen" };
        var widget = Render<SubjectComponent>(parameters => parameters
            .Add(component => component.Subject, card)
            .Add(component => component.Type, SubjectComponentType.Widget));
        Assert.DoesNotContain("Kitchen", widget.Markup, StringComparison.Ordinal);

        // Act
        _graph.Storage.Children = new Dictionary<string, IInterceptorSubject>(_graph.Storage.Children) { ["card"] = card };

        // Assert
        widget.WaitForAssertion(() => Assert.Contains("Kitchen", widget.Markup, StringComparison.Ordinal));
    }
}
