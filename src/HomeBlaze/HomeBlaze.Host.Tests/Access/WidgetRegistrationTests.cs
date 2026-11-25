using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Storage.Blazor.Tests;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Blazor;

namespace HomeBlaze.Host.Tests.Access;

/// <summary>
/// A widget whose subject is not registered yet, as right after a replacement, renders once the subject is registered and
/// shown to the viewer, as the application tracks the reads of every render.
/// </summary>
public sealed class WidgetRegistrationTests : BunitContext, IAsyncLifetime
{
    private readonly TestUserPermissions _permissions = new();
    private PageTestGraph _graph = null!;

    public WidgetRegistrationTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices(options => options.PopoverOptions.CheckForPopoverProvider = false);
        Services.AddBlazorSubjectTracking(options => options.ThrottleMilliseconds = 0);
        Services.AddSingleton<IUserPermissions>(_permissions);
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        Services.AddSingleton(new SubjectComponentRegistry(new TypeProvider().AddAssembly(typeof(Widget).Assembly)));
        Services.AddSingleton(TimeProvider.System);
    }

    public async Task InitializeAsync()
    {
        _graph = await PageTestGraph.CreateAsync("Some text.");
        var rootManager = _graph.Services.GetRequiredService<RootManager>();
        rootManager.Root = _graph.Storage;
        Services.AddSingleton(rootManager);
        Services.AddSingleton(_graph.Services.GetRequiredService<SubjectPathResolver>());

        // After the last service: the tracking of the reads of a render asks whether the renderer is interactive.
        SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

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
