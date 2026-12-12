using Bunit;
using HomeBlaze.Authentication.Blazor.Components;
using HomeBlaze.Authentication.Blazor.Tests.Permissions.TestGraph;
using HomeBlaze.Authorization.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MudBlazor;
using MudBlazor.Services;
using Xunit;

namespace HomeBlaze.Authentication.Blazor.Tests.Components;

/// <summary>
/// A bUnit context for the account components over a <see cref="PermissionsTestGraph"/>: the services of a circuit of its
/// viewer, MudBlazor and an antiforgery token.
/// </summary>
public abstract class AccountComponentsTestContext : BunitContext, IAsyncLifetime
{
    public const string TokenFieldName = "__RequestVerificationToken";
    public const string TokenValue = "test-antiforgery-token";

    private PermissionsTestGraph? _graph;

    protected AccountComponentsTestContext()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton<AntiforgeryStateProvider>(new TestAntiforgeryStateProvider());
        Services.AddScoped<RequestTransport>();
        Services.AddScoped(provider => new ComponentStatePersistenceManager(NullLogger<ComponentStatePersistenceManager>.Instance, provider));
        Services.AddScoped(provider => provider.GetRequiredService<ComponentStatePersistenceManager>().State);
    }

    internal PermissionsTestGraph Graph => _graph ?? throw new InvalidOperationException("Call UseGraphAsync first.");

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        if (_graph is not null)
        {
            await _graph.DisposeAsync();
        }
    }

    /// <summary>Creates the graph, see <see cref="PermissionsTestGraph.CreateAsync"/>, and registers its services of the viewer.</summary>
    internal async Task<PermissionsTestGraph> UseGraphAsync(IReadOnlyCollection<string>? roles, IReadOnlyCollection<string>? anonymousRoles = null)
    {
        _graph = await PermissionsTestGraph.CreateAsync(roles, anonymousRoles: anonymousRoles);
        Services.AddSingleton(_graph.CurrentUser);
        Services.AddSingleton<IUserPermissions>(_graph.Permissions);
        Services.AddSingleton(_graph.Services.GetRequiredService<IAuthorizationService>());
        Services.AddSingleton(_graph.AuthenticationStateProvider);
        Services.AddSingleton(_graph.UserStore);
        Services.AddSingleton(_graph.Services.GetRequiredService<IOptions<IdentityOptions>>());
        return _graph;
    }

    /// <summary>Renders the dialog provider within the cascading authentication state, as the layout of the app does.</summary>
    internal IRenderedComponent<CascadingAuthenticationState> RenderDialogProvider() =>
        Render<CascadingAuthenticationState>(parameters => parameters.AddChildContent(builder =>
        {
            builder.OpenComponent<MudPopoverProvider>(0);
            builder.CloseComponent();
            builder.OpenComponent<MudDialogProvider>(1);
            builder.CloseComponent();
        }));

    private sealed class TestAntiforgeryStateProvider : AntiforgeryStateProvider
    {
        public override AntiforgeryRequestToken GetAntiforgeryToken() => new(TokenValue, TokenFieldName);
    }
}
