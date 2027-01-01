using AngleSharp.Dom;
using Bunit;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Inputs;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Services.Lifecycle;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Virtual.Components.Tests;

/// <summary>
/// The bUnit context with the services of the edit components of the subject types with entries. A test class owns one
/// instead of deriving from <see cref="BunitContext"/>: the popover services of MudBlazor can only be disposed
/// asynchronously, and xUnit disposes a test class synchronously.
/// </summary>
internal sealed class EditorTestContext : IAsyncDisposable
{
    private readonly BunitContext _context = new();
    private readonly IRenderedComponent<MudPopoverProvider> _popovers;

    public EditorTestContext()
    {
        _context.JSInterop.Mode = JSRuntimeMode.Loose;
        _context.Services.AddMudServices();
        _context.Services.AddSingleton(TimeProvider.System);
        _context.Services.AddScoped<PreviewTicker>();
        _context.Services.AddScoped<ITimeZoneDisplay, TimeZoneDisplayService>();
        var graphContext = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithParents()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer)
            .WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer);
        Resolver = new SubjectPathResolver(graphContext, () => null);
        // The root gives the reader a policy; without one it denies every member.
        Meter = new TestMeter(graphContext);
        Authorization = new AuthorizationService(graphContext, () => Meter);
        _context.Services.AddSingleton(Resolver);
        _context.Services.AddSingleton(Authorization);
        _context.Services.AddSingleton<IUserPermissions>(Permissions);
        _popovers = _context.Render<MudPopoverProvider>();
    }

    public SubjectPathResolver Resolver { get; }

    public AuthorizationService Authorization { get; }

    public TestMeter Meter { get; }

    public TestUserPermissions Permissions { get; } = new();

    public IRenderedComponent<TComponent> Render<TComponent>(IInterceptorSubject subject)
        where TComponent : IComponent, ISubjectEditComponent =>
        _context.Render<TComponent>(parameters => parameters.Add(component => component.Subject, subject));

    /// <summary>Opens the list of problems in the row of the tabs and gets its entries.</summary>
    public async Task<IReadOnlyList<IElement>> OpenProblemsAsync<TComponent>(IRenderedComponent<TComponent> editor)
        where TComponent : IComponent
    {
        await editor.Find("[data-testid=virtual-problems] button").ClickAsync();
        return _popovers.FindAll("[data-testid=virtual-errors] .mud-menu-item");
    }

    /// <summary>Clicks the choice with the text in the open popover, such as an item of a select.</summary>
    public Task ChooseAsync(string text) =>
        _popovers.FindAll(".mud-list-item").Single(item => item.TextContent.Trim() == text).ClickAsync();

    public Task DisposeComponentsAsync() => _context.DisposeComponentsAsync();

    public ValueTask DisposeAsync() => _context.DisposeAsync();
}
