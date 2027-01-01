using System.Text.Json;
using HomeBlaze.Authentication.Data;
using HomeBlaze.Authentication.Internal;
using HomeBlaze.Authentication.Roles;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Tests;
using HomeBlaze.Authorization.Tests.Subjects;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Xunit;
using AuthorizationSubject = HomeBlaze.Authorization.Authorization;

namespace HomeBlaze.Authentication.Tests;

/// <summary>
/// A migrated <see cref="TestDatabase"/> seeded by <see cref="AdminSeeding"/> with the built-in roles and users and an
/// <c>admin</c> with the administrator setting, with a graph holding an <see cref="AuthorizationSubject"/>, the
/// <see cref="AuthorizationService"/> over it, a <see cref="RootManager"/> and a loaded <see cref="RoleStore"/> and
/// <see cref="UserStore"/> projecting into it.
/// </summary>
internal sealed class AuthenticationTestGraph : IAsyncDisposable
{
    private readonly TestDatabase _database;
    private readonly RootManager _rootManager;
    private readonly ServiceProvider _services;
    private readonly List<AsyncServiceScope> _scopes = [];

    private AuthenticationTestGraph(
        TestDatabase database,
        RootManager rootManager,
        ServiceProvider services,
        TestRoot root,
        AuthorizationService authorizationService,
        RoleStore roleStore,
        UserStore userStore)
    {
        _database = database;
        _rootManager = rootManager;
        _services = services;
        Root = root;
        AuthorizationService = authorizationService;
        RoleStore = roleStore;
        UserStore = userStore;
    }

    public TestRoot Root { get; }

    public AuthorizationSubject Authorization => (AuthorizationSubject)Root.Children["Authorization"];

    public AuthorizationService AuthorizationService { get; }

    public RoleStore RoleStore { get; }

    public UserStore UserStore { get; }

    /// <summary>The authentication database, initialized.</summary>
    public required AuthenticationDatabase Database { get; init; }

    /// <summary>The path of the database file.</summary>
    public string DatabasePath => _database.Path;

    /// <summary>The time of the user store and of initial passwords, starting now.</summary>
    public required FakeTimeProvider Time { get; init; }

    /// <summary>
    /// A user manager of a new scope, disposed with the graph, so that it never returns a user loaded before another
    /// scope changed it.
    /// </summary>
    public UserManager<ApplicationUser> UserManager
    {
        get
        {
            var scope = _services.CreateAsyncScope();
            _scopes.Add(scope);
            return scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        }
    }

    /// <summary>A role manager of a new scope, disposed with the graph.</summary>
    public RoleManager<ApplicationRole> RoleManager
    {
        get
        {
            var scope = _services.CreateAsyncScope();
            _scopes.Add(scope);
            return scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        }
    }

    private AuthorizationProjection Projection { get; init; } = null!;

    /// <summary>The id of the seeded <c>admin</c>, a full administrator.</summary>
    public string AdminUserId => UserStore.GetUserId(AdminSeeding.AdminUserName)!;

    /// <summary>The password <see cref="CreateAsync"/> gives the seeded <c>admin</c> when it claims them.</summary>
    public const string AdminPassword = "admin-test-password";

    /// <summary>The password of the users of <see cref="AddPersonAsync"/>.</summary>
    public const string PersonPassword = "person-test-password";

    /// <summary>
    /// Creates a graph over a seeded database. With <paramref name="claimsAdministrator"/>, the seeded <c>admin</c> has set
    /// <see cref="AdminPassword"/>, so that they may act; otherwise they keep the empty password of seeding and must change
    /// it first.
    /// </summary>
    public static async Task<AuthenticationTestGraph> CreateAsync(bool claimsAdministrator = true)
    {
        var graph = await CreateEmptyAsync();
        Assert.Equal(SeedOutcome.Seeded, await graph.SeedAsync());
        if (claimsAdministrator)
        {
            await graph.SetPasswordAsync(AdminSeeding.AdminUserName, AdminPassword);
        }

        return graph;
    }

    /// <summary>Creates a graph over an initialized database without any role or user rows.</summary>
    public static async Task<AuthenticationTestGraph> CreateEmptyAsync()
    {
        var database = new TestDatabase();
        var authenticationDatabase = new AuthenticationDatabase(database.Path, database.CreateContext, NullLogger<AuthenticationDatabase>.Instance);
        await authenticationDatabase.InitializeAsync(CancellationToken.None);

        var services = CreateServices(database);
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);

        var context = TestContext.Create();
        TestRoot? root = null;
        var authorizationService = new AuthorizationService(context, () => root);
        root = new TestRoot(context)
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = new AuthorizationSubject() }
        };

        var projection = new AuthorizationProjection();
        projection.Attach((AuthorizationSubject)root.Children["Authorization"]);

        var typeProvider = new TypeProvider();
        var rootManager = new RootManager(
            new SubjectTypeRegistry(typeProvider),
            new ConfigurableSubjectSerializer(typeProvider, services),
            context,
            new SubjectPathResolver(context, () => root),
            new HomeBlaze.Services.Messaging.EventBus());
        var gate = new AuthorizationChangeGate();
        UserStore? userStore = null;
        var roleStore = new RoleStore(
            new TestDbContextFactory(database),
            authorizationService,
            rootManager,
            () => userStore!.GetAllRoleSets(),
            projection,
            gate);
        userStore = new UserStore(
            services.GetRequiredService<IServiceScopeFactory>(),
            authorizationService,
            roleStore,
            projection,
            gate,
            time);
        await roleStore.LoadAsync(CancellationToken.None);
        await userStore.LoadAsync(CancellationToken.None);

        return new AuthenticationTestGraph(database, rootManager, services, root, authorizationService, roleStore, userStore)
        {
            Database = authenticationDatabase,
            Time = time,
            Projection = projection
        };
    }

    /// <summary>Seeds the database with <see cref="AdminSeeding.SeedAsync"/> and reloads the roles and users.</summary>
    public async Task<SeedOutcome> SeedAsync()
    {
        var outcome = await AdminSeeding.SeedAsync(_services.GetRequiredService<IServiceScopeFactory>(), Database, CancellationToken.None);
        await RoleStore.LoadAsync(CancellationToken.None);
        await UserStore.LoadAsync(CancellationToken.None);
        return outcome;
    }

    /// <summary>Replaces the empty password of the administrator with <see cref="AdminSeeding.ReplaceEmptyPasswordAsync"/>.</summary>
    public Task ReplaceEmptyPasswordAsync() =>
        AdminSeeding.ReplaceEmptyPasswordAsync(_services.GetRequiredService<IServiceScopeFactory>(), Database, CancellationToken.None);

    /// <summary>Resets the administrator with <see cref="AdminSeeding.ResetAdminAsync"/> and reloads the roles and users.</summary>
    public async Task ResetAdminAsync()
    {
        await AdminSeeding.ResetAdminAsync(_services.GetRequiredService<IServiceScopeFactory>(), Database, CancellationToken.None);
        await RoleStore.LoadAsync(CancellationToken.None);
        await UserStore.LoadAsync(CancellationToken.None);
    }

    /// <summary>Creates a person named <paramref name="userName"/> without roles directly in the database and reloads the users.</summary>
    public async Task<ApplicationUser> CreateUserAsync(string userName)
    {
        var user = new ApplicationUser { UserName = userName };
        Assert.True((await UserManager.CreateAsync(user)).Succeeded);
        await UserStore.LoadAsync(CancellationToken.None);
        return user;
    }

    /// <summary>Sets when the lockout of the user named <paramref name="userName"/> ends, as after failed sign-ins, and reloads the users.</summary>
    public async Task SetLockoutEndAsync(string userName, DateTimeOffset? lockoutEnd)
    {
        var userManager = UserManager;
        var user = (await userManager.FindByNameAsync(userName))!;
        Assert.True((await userManager.SetLockoutEndDateAsync(user, lockoutEnd)).Succeeded);
        await UserStore.LoadAsync(CancellationToken.None);
    }

    /// <summary>Stores whether the user named <paramref name="userName"/> is an administrator directly in the database, bypassing the user store's rules, and reloads the users.</summary>
    public async Task SetAdministratorFlagAsync(string userName, bool isAdministrator)
    {
        var userManager = UserManager;
        var user = (await userManager.FindByNameAsync(userName))!;
        user.IsAdministrator = isAdministrator;
        Assert.True((await userManager.UpdateAsync(user)).Succeeded);
        await UserStore.LoadAsync(CancellationToken.None);
    }

    /// <summary>
    /// Creates a custom role named <paramref name="roleName"/> whose definition does not compile directly in the database,
    /// bypassing the role store's validation, assigns it to the user named <paramref name="userName"/>, and reloads the
    /// roles and users.
    /// </summary>
    public async Task AssignRoleThatDoesNotCompileAsync(string userName, string roleName)
    {
        var role = new AuthorizationRole { Name = roleName, Allow = [new PermissionRule { Paths = ["/Home/**"], Actions = [PermissionAction.Read] }] };
        Assert.True((await RoleManager.CreateAsync(new ApplicationRole { Name = roleName, Definition = JsonSerializer.Serialize(role, JsonSerializerOptions.Strict) })).Succeeded);
        var userManager = UserManager;
        Assert.True((await userManager.AddToRoleAsync((await userManager.FindByNameAsync(userName))!, roleName)).Succeeded);
        await RoleStore.LoadAsync(CancellationToken.None);
        await UserStore.LoadAsync(CancellationToken.None);
    }

    /// <summary>Creates a context of the database.</summary>
    public AuthenticationDbContext CreateDbContext() => _database.CreateContext();

    /// <summary>
    /// Attaches a principal holding <paramref name="roleNames"/> to the root, which the role store finds and renames; it is
    /// part of no configuration, so a rename that changes it warns that its configuration was not written.
    /// </summary>
    public TestPrincipal AddPrincipal(string[] roleNames)
    {
        var principal = new TestPrincipal { Roles = roleNames };
        Root.Children = new Dictionary<string, IInterceptorSubject>(Root.Children) { [$"Principal{Root.Children.Count}"] = principal };
        return principal;
    }

    /// <summary>Adds a user holding <paramref name="roleNames"/> as the seeded <c>admin</c>.</summary>
    public async Task AddUserAsync(string userName, IReadOnlyCollection<string> roleNames)
    {
        var result = await AdministrationAs(AdminUserId).AddUserAsync(userName, null, roleNames, CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    /// <summary>
    /// Adds a user holding <paramref name="roleNames"/> as the seeded <c>admin</c>, who then replaced their initial password
    /// with <see cref="PersonPassword"/>, so that they may act.
    /// </summary>
    public async Task AddPersonAsync(string userName, IReadOnlyCollection<string> roleNames)
    {
        await AddUserAsync(userName, roleNames);
        await SetPasswordAsync(userName, PersonPassword);
    }

    /// <summary>
    /// Adds a user holding <paramref name="roleNames"/> who may act, see <see cref="AddPersonAsync"/>, and makes them an
    /// administrator as the seeded <c>admin</c>.
    /// </summary>
    public async Task AddAdministratorAsync(string userName, IReadOnlyCollection<string>? roleNames = null)
    {
        await AddPersonAsync(userName, roleNames ?? []);
        var result = await AdministrationAs(AdminUserId).SetAdministratorAsync(userName, true, CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    /// <summary>Makes Identity refuse to store a user for which the predicate holds; null stores every user.</summary>
    public Func<ApplicationUser, bool>? FailUserUpdatesWhen
    {
        get => _services.GetRequiredService<TestUserValidator>().FailWhen;
        set => _services.GetRequiredService<TestUserValidator>().FailWhen = value;
    }

    /// <summary>
    /// Awaited before Identity stores a user, so that a store write holds the <see cref="AuthorizationChangeGate"/>
    /// until the task completes; null holds nothing.
    /// </summary>
    public Func<ApplicationUser, Task>? HoldUserUpdatesWhile
    {
        get => _services.GetRequiredService<TestUserValidator>().HoldWhile;
        set => _services.GetRequiredService<TestUserValidator>().HoldWhile = value;
    }

    /// <summary>Detaches the projection from the authorization subject, as when no such subject exists.</summary>
    public void DetachProjection() => Projection.Attach(null);

    /// <summary>Attaches the projection again to the authorization subject it is attached to, as a late notice of its attach does.</summary>
    public void AttachProjectionAgain() => Projection.Attach(Authorization);

    /// <summary>Sets the password of the user named <paramref name="userName"/>, as after the user replaced their initial password, and reloads the users.</summary>
    public async Task SetPasswordAsync(string userName, string password)
    {
        await using var scope = _services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await userManager.FindByNameAsync(userName))!;
        user.PasswordHash = userManager.PasswordHasher.HashPassword(user, password);
        user.ClearRequiredPasswordChange();
        // As setting a password does, which ends the other sessions of the user.
        Assert.True((await userManager.UpdateSecurityStampAsync(user)).Succeeded);
        await UserStore.LoadAsync(CancellationToken.None);
    }

    /// <summary>Gets the stored user named <paramref name="userName"/> and whether <paramref name="password"/> is their password.</summary>
    public async Task<(ApplicationUser User, bool IsPassword)> GetStoredUserAsync(string userName, string password)
    {
        await using var scope = _services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await userManager.FindByNameAsync(userName))!;
        return (user, await userManager.CheckPasswordAsync(user, password));
    }

    /// <summary>Gets the user administration of the user with <paramref name="userId"/>; null for nobody signed in.</summary>
    public IUserAdministration AdministrationAs(string? userId) => new UserAdministration(UserStore, () => userId);

    /// <summary>Gets the stored security stamp of the user with <paramref name="userId"/>.</summary>
    public async Task<string?> GetSecurityStampAsync(string userId)
    {
        await using var context = _database.CreateContext();
        return await context.Users.Where(user => user.Id == userId).Select(user => user.SecurityStamp).SingleAsync();
    }

    /// <summary>Counts the stored role assignments of the user with <paramref name="userId"/>.</summary>
    public async Task<int> CountRolesAsync(string userId)
    {
        await using var context = _database.CreateContext();
        return await context.UserRoles.CountAsync(role => role.UserId == userId);
    }

    /// <summary>Gets the names of the built-in role rows of the database.</summary>
    public async Task<List<string?>> GetBuiltInRoleNamesAsync()
    {
        await using var context = _database.CreateContext();
        return await context.Roles.Where(role => role.IsBuiltIn).Select(role => role.Name).ToListAsync();
    }

    /// <summary>Gets the names of the custom role rows of the database.</summary>
    public async Task<List<string?>> GetStoredRoleNamesAsync()
    {
        await using var context = _database.CreateContext();
        return await context.Roles.Where(role => !role.IsBuiltIn).Select(role => role.Name).ToListAsync();
    }

    public async ValueTask DisposeAsync()
    {
        AuthorizationService.Dispose();
        _rootManager.Dispose();
        foreach (var scope in _scopes)
        {
            await scope.DisposeAsync();
        }

        await _services.DisposeAsync();
        _database.Dispose();
    }

    private static ServiceProvider CreateServices(TestDatabase database)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TestUserValidator>();
        services.AddSingleton<IUserValidator<ApplicationUser>>(provider => provider.GetRequiredService<TestUserValidator>());
        services.AddDbContext<AuthenticationDbContext>(options => options.UseSqlite($"Data Source={database.Path}"));
        services.AddIdentityCore<ApplicationUser>(AuthenticationDatabaseServiceCollectionExtensions.ConfigureIdentityOptions)
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<AuthenticationDbContext>();
        return services.BuildServiceProvider();
    }

    private sealed class TestDbContextFactory(TestDatabase database) : IDbContextFactory<AuthenticationDbContext>
    {
        public AuthenticationDbContext CreateDbContext() => database.CreateContext();
    }
}
