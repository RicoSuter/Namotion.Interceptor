using System.Security.Claims;
using HomeBlaze.Authentication.Blazor.Permissions;
using HomeBlaze.Authentication.Data;
using HomeBlaze.Authentication.Internal;
using HomeBlaze.Authorization;
using HomeBlaze.Services.Lifecycle;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Xunit;
using AuthorizationService = HomeBlaze.Authorization.AuthorizationService;
using AuthorizationSubject = HomeBlaze.Authorization.Authorization;

namespace HomeBlaze.Authentication.Blazor.Tests.Permissions.TestGraph;

/// <summary>
/// A graph of a root holding an <see cref="AuthorizationSubject"/> (<c>/Authorization</c>), a
/// <see cref="PermissionsTestStorage"/> (<c>/Storage</c>) and a <see cref="PermissionsTestDevice"/> (<c>/Device</c>), over a seeded
/// authentication database registered with <c>AddHomeBlazeAuthentication</c> and <c>AddHomeBlazeWebAuthentication</c>,
/// and the <see cref="PolicyUserPermissions"/> of a viewer: the person <see cref="TestUserName"/> signed in, or a visitor
/// who is not signed in.
/// </summary>
internal sealed class PermissionsTestGraph : IAsyncDisposable
{
    public const string TestUserName = "permissions";

    private readonly ServiceProvider _services;
    private readonly string _databasePath;
    private readonly TestAuthenticationStateProvider _authenticationState = new();
    private CurrentUser? _currentUser;

    private PermissionsTestGraph(ServiceProvider services, string databasePath, PermissionsTestRoot root)
    {
        _services = services;
        _databasePath = databasePath;
        Root = root;
    }

    public PermissionsTestRoot Root { get; }

    public AuthorizationSubject Authorization => (AuthorizationSubject)Root.Children["Authorization"];

    public PermissionsTestStorage Storage => (PermissionsTestStorage)Root.Children["Storage"];

    public PermissionsTestDevice Device => (PermissionsTestDevice)Root.Children["Device"];

    public UserStore UserStore => _services.GetRequiredService<UserStore>();

    public RoleStore RoleStore => _services.GetRequiredService<RoleStore>();

    public AuthorizationService AuthorizationService => _services.GetRequiredService<AuthorizationService>();

    /// <summary>The current user of the viewer, which <see cref="Permissions"/> follows.</summary>
    public CurrentUser CurrentUser => _currentUser!;

    /// <summary>The viewer access of the viewer.</summary>
    public PolicyUserPermissions Permissions { get; private set; } = null!;

    /// <summary>The services of the graph.</summary>
    public IServiceProvider Services => _services;

    /// <summary>The authentication state of the viewer, which <see cref="CurrentUser"/> follows.</summary>
    public AuthenticationStateProvider AuthenticationStateProvider => _authenticationState;

    /// <summary>
    /// Creates the graph with the viewer signed in holding <paramref name="roles"/>, or, when null, not signed in.
    /// </summary>
    /// <param name="roles">The roles of the person <see cref="TestUserName"/>; null for a visitor who is not signed in.</param>
    /// <param name="customRoles">The custom roles saved before the viewer is added.</param>
    /// <param name="anonymousRoles">The roles of the built-in user of visitors who are not signed in; null for none.</param>
    /// <param name="isAdministrator">Whether the person <see cref="TestUserName"/> is an administrator; requires <paramref name="roles"/>.</param>
    public static async Task<PermissionsTestGraph> CreateAsync(
        IReadOnlyCollection<string>? roles,
        IReadOnlyCollection<AuthorizationRole>? customRoles = null,
        IReadOnlyCollection<string>? anonymousRoles = null,
        bool isAdministrator = false)
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"homeblaze-viewer-{Guid.NewGuid():N}.db");
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer)
            .WithService<IPropertyLifecycleHandler>(() => new PropertyAttributeInitializer(), handler => handler is PropertyAttributeInitializer);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [$"{AuthenticationOptions.SectionName}:{nameof(AuthenticationOptions.Database)}"] = databasePath })
            .Build();

        PermissionsTestRoot? root = null;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton(context);
        // Over the root of this graph, which has no RootManager to take it from.
        services.AddSingleton(serviceProvider => new AuthorizationService(
            context, () => root, serviceProvider.GetService<ILogger<AuthorizationService>>()));
        services.AddHomeBlazeAuthentication(configuration);
        services.AddHomeBlazeWebAuthentication();
        var provider = services.BuildServiceProvider();

        // The service observes the graph from its creation, so it is created before the subjects.
        _ = provider.GetRequiredService<AuthorizationService>();
        root = new PermissionsTestRoot(context)
        {
            Children = new Dictionary<string, IInterceptorSubject>
            {
                ["Authorization"] = new AuthorizationSubject(),
                ["Storage"] = new PermissionsTestStorage(),
                ["Device"] = new PermissionsTestDevice()
            }
        };

        var graph = new PermissionsTestGraph(provider, databasePath, root);
        try
        {
            await graph.InitializeAsync(roles, customRoles ?? [], anonymousRoles, isAdministrator);
        }
        catch
        {
            await graph.DisposeAsync();
            throw;
        }

        return graph;
    }

    /// <summary>Adds the user named <paramref name="userName"/> holding <paramref name="roles"/> as the seeded <c>admin</c> and returns them as the graph shows them.</summary>
    public async Task<User> AddUserAsync(string userName, IReadOnlyCollection<string>? roles = null)
    {
        var result = await AdministrationAsAdmin.AddUserAsync(userName, null, roles ?? [BuiltInRoles.ReaderName], CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
        return Authorization.Users[userName];
    }

    /// <summary>Replaces the roles of the viewer as the seeded <c>admin</c>.</summary>
    public async Task SetRolesAsync(IReadOnlyCollection<string> roles)
    {
        var result = await AdministrationAsAdmin.SetRolesAsync(TestUserName, roles, CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    /// <summary>Sets whether the user named <paramref name="userName"/> is an administrator, as the seeded <c>admin</c>.</summary>
    public async Task SetAdministratorAsync(string userName, bool isAdministrator)
    {
        var result = await AdministrationAsAdmin.SetAdministratorAsync(userName, isAdministrator, CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    /// <summary>Locks or unlocks the user named <paramref name="userName"/> as the seeded <c>admin</c>.</summary>
    public async Task SetLockedAsync(string userName, bool isLocked)
    {
        var result = await AdministrationAsAdmin.SetLockedAsync(userName, isLocked, CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    /// <summary>
    /// Stores the administrator flag of the user named <paramref name="userName"/> in the database, past the rules of the
    /// store, such as on a built-in user, and reloads them into the store.
    /// </summary>
    public async Task StoreAdministratorFlagAsync(string userName, bool isAdministrator)
    {
        string userId;
        await using (var scope = _services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await userManager.FindByNameAsync(userName))!;
            user.IsAdministrator = isAdministrator;
            Assert.True((await userManager.UpdateAsync(user)).Succeeded);
            userId = user.Id;
        }

        await UserStore.RefreshUserAsync(userId, CancellationToken.None);
    }

    /// <summary>Removes the viewer as the seeded <c>admin</c>, while their principal stays signed in.</summary>
    public async Task RemoveTestUserAsync()
    {
        var result = await AdministrationAsAdmin.RemoveAsync(TestUserName, CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    /// <summary>Signs the viewer out, as a circuit whose authentication state became anonymous.</summary>
    public void SignOut() => _authenticationState.SetPrincipal(new ClaimsPrincipal(new ClaimsIdentity()));

    /// <summary>
    /// Stores whether the person <see cref="TestUserName"/> must change their password, as a reset or setting it does,
    /// and signs them in as the viewer.
    /// </summary>
    public async Task SignInTestUserAsync(bool mustChangePassword = false)
    {
        await SetMustChangePasswordAsync(mustChangePassword);
        _authenticationState.SetPrincipal(CreateTestUserPrincipal());
    }

    /// <summary>
    /// Stores whether the person <see cref="TestUserName"/> must change their password, without changing their security
    /// stamp, and reloads them into the store.
    /// </summary>
    public async Task SetMustChangePasswordAsync(bool mustChangePassword)
    {
        string userId;
        await using (var scope = _services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await userManager.FindByNameAsync(TestUserName))!;
            if (mustChangePassword)
            {
                user.InitialPasswordExpiry = DateTimeOffset.UtcNow + UserChangeResult.InitialPasswordLifetime;
            }
            else
            {
                user.ClearRequiredPasswordChange();
            }

            Assert.True((await userManager.UpdateAsync(user)).Succeeded);
            userId = user.Id;
        }

        await UserStore.RefreshUserAsync(userId, CancellationToken.None);
    }

    /// <summary>
    /// Stores whether the seeded <c>admin</c> chose a password, without which they may do nothing, and reloads them into the
    /// store; the graph claims them, so that they may act.
    /// </summary>
    public async Task SetAdministratorClaimedAsync(bool isClaimed)
    {
        string userId;
        await using (var scope = _services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await userManager.FindByNameAsync(AdminSeeding.AdminUserName))!;
            user.AllowsEmptyPassword = !isClaimed;
            Assert.True((await userManager.UpdateAsync(user)).Succeeded);
            userId = user.Id;
        }

        await UserStore.RefreshUserAsync(userId, CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        Permissions?.Dispose();
        _currentUser?.Dispose();
        var connectionString = AuthenticationDatabasePool.GetConnectionString(_services);
        await _services.DisposeAsync();
        AuthenticationDatabasePool.Clear(connectionString);
        File.Delete(_databasePath);
        File.Delete(AdminSeeding.MarkerPath(_databasePath));
    }

    private IUserAdministration AdministrationAsAdmin => new UserAdministration(UserStore, () => UserStore.GetUserId(AdminSeeding.AdminUserName));

    private async Task InitializeAsync(
        IReadOnlyCollection<string>? roles, IReadOnlyCollection<AuthorizationRole> customRoles, IReadOnlyCollection<string>? anonymousRoles, bool isAdministrator)
    {
        var database = _services.GetRequiredService<AuthenticationDatabase>();
        await database.InitializeAsync(CancellationToken.None);
        Assert.Equal(SeedOutcome.Seeded, await AdminSeeding.SeedAsync(_services.GetRequiredService<IServiceScopeFactory>(), database, CancellationToken.None));

        _services.GetRequiredService<AuthorizationProjection>().Attach(Authorization);
        var roleStore = _services.GetRequiredService<RoleStore>();
        await roleStore.LoadAsync(CancellationToken.None);
        await UserStore.LoadAsync(CancellationToken.None);
        await SetAdministratorClaimedAsync(true);

        foreach (var role in customRoles)
        {
            var saved = await roleStore.SaveRoleAsync(null, null, role, null, CancellationToken.None);
            Assert.True(saved.Succeeded, saved.Error);
        }

        if (anonymousRoles is not null)
        {
            var result = await AdministrationAsAdmin.SetRolesAsync(NameRules.AnonymousUserName, anonymousRoles, CancellationToken.None);
            Assert.True(result.Succeeded, result.Error);
        }

        if (roles is not null)
        {
            await AddUserAsync(TestUserName, roles);
            if (isAdministrator)
            {
                await SetAdministratorAsync(TestUserName, true);
            }

            // As after setting a password, without which the person may do nothing.
            await SetMustChangePasswordAsync(false);
            _authenticationState.SetPrincipal(CreateTestUserPrincipal());
        }
        else
        {
            Assert.False(isAdministrator);
        }

        _currentUser = new CurrentUser(
            _authenticationState, UserStore, _services.GetRequiredService<ILogger<CurrentUser>>());
        Permissions = new PolicyUserPermissions(AuthorizationService, _currentUser, _services.GetRequiredService<ILogger<PolicyUserPermissions>>());
    }

    /// <summary>Creates the principal of the test user, as a request that the user signed in with authenticates it.</summary>
    public ClaimsPrincipal CreateTestUserPrincipal() => CreatePrincipal(UserStore.GetUserId(TestUserName)!, TestUserName);

    /// <summary>Creates the principal of a session of the user with <paramref name="userId"/>, which the store need not know.</summary>
    public static ClaimsPrincipal CreatePrincipal(string userId, string userName) =>
        new(new ClaimsIdentity(
            [new Claim(HomeBlazeClaimTypes.UserId, userId), new Claim(ClaimTypes.Name, userName)],
            authenticationType: "Test"));

    /// <summary>The authentication state of a circuit, which a test sets; not signed in until then.</summary>
    private sealed class TestAuthenticationStateProvider : AuthenticationStateProvider
    {
        private volatile Task<AuthenticationState> _state = Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));

        public override Task<AuthenticationState> GetAuthenticationStateAsync() => _state;

        public void SetPrincipal(ClaimsPrincipal principal)
        {
            _state = Task.FromResult(new AuthenticationState(principal));
            NotifyAuthenticationStateChanged(_state);
        }
    }
}
