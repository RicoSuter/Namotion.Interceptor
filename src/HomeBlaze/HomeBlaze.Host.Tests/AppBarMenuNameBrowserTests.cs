using Bunit;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Host.Components.Layout;
using HomeBlaze.Host.TimeZones;
using HomeBlaze.Services.Clients;
using HomeBlaze.Services;
using HomeBlaze.Storage.Components.Tests;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Interceptor;

namespace HomeBlaze.Host.Tests;

/// <summary>The app bar menu offers to name the browser only to a viewer who may run the operation naming the browser of the circuit.</summary>
public sealed class AppBarMenuNameBrowserTests : BrowserTestContext
{
    private readonly ClientCircuitService _clientCircuits = new(TimeProvider.System, NullLogger<ClientCircuitService>.Instance);
    private readonly CurrentClientCircuit _currentCircuit = new();
    private PageTestGraph _graph = null!;

    public AppBarMenuNameBrowserTests()
    {
        Services.AddSingleton(_clientCircuits);
        Services.AddSingleton(_currentCircuit);
        Services.AddSingleton<DeveloperModeService>();
        Services.AddSingleton<TimeZoneInterop>();
    }

    public override async Task InitializeAsync() => _graph = await PageTestGraph.CreateAsync("Some text.");

    [Fact]
    public async Task WhenTheViewerIsNotAnAdministrator_ThenNameThisBrowserIsNotShown()
    {
        // Arrange
        Permissions.IsFullAdministrator = false;
        ConnectCircuit();

        // Act
        var cut = await RenderOpenMenuAsync();

        // Assert
        Assert.Empty(cut.FindAll("[data-testid='app-bar-menu-name-browser']"));
    }

    [Fact]
    public async Task WhenTheViewerIsAnAdministrator_ThenNameThisBrowserIsShown()
    {
        // Arrange
        Permissions.IsFullAdministrator = true;
        ConnectCircuit();

        // Act
        var cut = await RenderOpenMenuAsync();

        // Assert
        Assert.NotEmpty(cut.FindAll("[data-testid='app-bar-menu-name-browser']"));
    }

    private async Task<IRenderedComponent<MudPopoverProvider>> RenderOpenMenuAsync()
    {
        // The items of the menu render in the popover provider.
        var provider = Render<MudPopoverProvider>();
        var menu = Render<AppBarMenu>();
        await menu.Find("button").ClickAsync(new MouseEventArgs());
        return provider;
    }

    private void ConnectCircuit()
    {
        var renamed = new RenamedCircuit(_graph.Services.GetRequiredService<IInterceptorSubjectContext>());
        var member = renamed.TryGetMethodMember(nameof(RenamedCircuit.RenameAsync));
        var circuit = _clientCircuits.Connect(null, ClientRequestDetails.None, new NoCallbacks());
        _clientCircuits.SetRenameMemberResolver(resolved => ReferenceEquals(resolved, circuit) ? member : null);
        _currentCircuit.Circuit = circuit;
    }

    private sealed class NoCallbacks : IClientCircuitCallbacks
    {
        public Task ShowNotificationAsync(Notification notification, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoreClientTokenAsync(string token) => Task.CompletedTask;
    }
}
