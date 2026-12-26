using HomeBlaze.Authentication.Roles;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;

namespace HomeBlaze.Authentication.Internal;

/// <summary>
/// Once the root is loaded, initializes the authentication database, seeds it, loads the roles and users, and keeps
/// them shown in the single <c>Authorization</c> subject, adding one to the root storage when none exists, then marks the
/// database ready (<see cref="AuthenticationDatabase.MarkReady"/>). Runs in the background, so that the web host starts
/// even while the root does not load; until then every page shows "authentication unavailable". A failure is logged and
/// leaves the database unavailable, without stopping the host.
/// </summary>
/// <remarks>
/// A failure to attach the projection or to add the <c>Authorization</c> subject is logged by the
/// <see cref="AuthorizationSubjectBinding"/>, and the startup still becomes ready without a projection. That fails closed
/// for administration: the role and user dialogs and every change of users need the subject, so they refuse.
/// </remarks>
internal sealed class AuthenticationStartup : BackgroundService
{
    /// <summary>Why authentication is unavailable when the roles and users cannot be shown in the graph.</summary>
    internal const string BindingFailedReason = "The roles and users could not be shown in the Authorization subject of the root storage.";

    private readonly RootManager _rootManager;
    private readonly AuthenticationDatabase _database;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RoleStore _roleStore;
    private readonly UserStore _userStore;
    private readonly AuthorizationSubjectBinding _binding;
    private readonly ILogger _logger;

    internal AuthenticationStartup(
        RootManager rootManager,
        AuthenticationDatabase database,
        IServiceScopeFactory scopeFactory,
        RoleStore roleStore,
        UserStore userStore,
        AuthorizationSubjectBinding binding,
        ILogger<AuthenticationStartup> logger)
    {
        _rootManager = rootManager;
        _database = database;
        _scopeFactory = scopeFactory;
        _roleStore = roleStore;
        _userStore = userStore;
        _binding = binding;
        _logger = logger;
    }

    /// <summary>The user name of <see cref="AuthenticationOptions.AutoSignIn"/>, or null.</summary>
    internal string? AutoSignInUserName { get; init; }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        IInterceptorSubject root;
        try
        {
            root = await _rootManager.RootLoaded.WaitAsync(stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(exception, "The root did not load, so authentication is unavailable.");
            _database.MarkUnavailable("The root did not load.");
            return;
        }

        await LoadAsync(stoppingToken);
        try
        {
            await _binding.StartAsync(root, stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(exception, "The roles and users could not be shown in the Authorization subject, so authentication is unavailable.");
            if (_database.IsAvailable)
            {
                _database.MarkUnavailable(BindingFailedReason);
            }

            return;
        }

        _database.MarkReady();
    }

    private void WarnAboutAutoSignIn()
    {
        if (AutoSignInUserName is null)
        {
            return;
        }

        if (!_userStore.IsActivePerson(AutoSignInUserName))
        {
            _logger.LogWarning(
                "Authentication:AutoSignIn names {UserName}, who does not exist, is built in, is locked or must change their password, so nobody is signed in automatically.",
                AutoSignInUserName);
        }
        else
        {
            _logger.LogWarning(
                "Authentication:AutoSignIn is set: everyone who reaches this instance is signed in as {UserName}, and /mcp accepts requests without a key. Use it only for test instances.",
                AutoSignInUserName);
        }
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _database.InitializeAsync(cancellationToken);
            var outcome = await AdminSeeding.SeedAsync(_scopeFactory, _database, cancellationToken);
            if (outcome == SeedOutcome.MarkerWithoutUsers)
            {
                _logger.LogError("Authentication is unavailable: {Reason}", _database.UnavailableReason);
            }

            if (string.Equals(AutoSignInUserName, AdminSeeding.AdminUserName, StringComparison.Ordinal) &&
                await AdminSeeding.ReplaceEmptyPasswordAsync(_scopeFactory, _database, cancellationToken))
            {
                _logger.LogInformation(
                    "Authentication:AutoSignIn replaced the empty password of {UserName} with a random one that nobody knows. To sign in by hand, run HomeBlaze once with --reset-admin and start it without the setting.",
                    AdminSeeding.AdminUserName);
            }

            if (_database.IsAvailable)
            {
                await _roleStore.LoadAsync(cancellationToken);
                await StarterRoles.SeedAsync(_roleStore, _logger, cancellationToken);
                await _userStore.LoadAsync(cancellationToken);
                if (_userStore.IsSeededAdministratorUnclaimed)
                {
                    _logger.LogWarning("The administrator {UserName} has an empty password; sign in with it and set a password.", AdminSeeding.AdminUserName);
                }

                WarnAboutAutoSignIn();
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(exception, "The authentication database could not be loaded, so authentication is unavailable.");
            // A reason recorded already, such as the failure of seeding, is the more precise one.
            if (_database.IsAvailable)
            {
                _database.MarkUnavailable("The roles and users could not be loaded from the authentication database.");
            }
        }
    }
}
