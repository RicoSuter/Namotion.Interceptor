using System.Security.Claims;
using HomeBlaze.Authentication.Components.Sessions;
using HomeBlaze.Authorization.Abstractions;
using Microsoft.Extensions.Logging;
using AuthorizationService = HomeBlaze.Authorization.AuthorizationService;

namespace HomeBlaze.Authentication.Components.Permissions;

/// <summary>
/// The permissions of the person or visitor of a request outside a circuit: decided once from the user of the request and
/// the roles the <see cref="UserStore"/> holds for them, by the rules of <see cref="PersonPermissions"/>. Thread-safe.
/// </summary>
internal sealed partial class RequestUserPermissionsFactory : IRequestUserPermissionsFactory
{
    private readonly AuthorizationService _authorizationService;
    private readonly UserStore _userStore;
    private readonly ILogger<RequestUserPermissionsFactory> _logger;

    public RequestUserPermissionsFactory(
        AuthorizationService authorizationService,
        UserStore userStore,
        ILogger<RequestUserPermissionsFactory> logger)
    {
        ArgumentNullException.ThrowIfNull(authorizationService);
        ArgumentNullException.ThrowIfNull(userStore);
        ArgumentNullException.ThrowIfNull(logger);

        _authorizationService = authorizationService;
        _userStore = userStore;
        _logger = logger;
    }

    /// <inheritdoc />
    public IUserPermissions Create(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        try
        {
            var identity = UserIdentity.From(user);
            if (identity.IsSignedIn && !UserIdentity.IsSessionAllowed(user, _userStore))
            {
                return FixedPermissions.DenyAll;
            }

            var inputs = identity.GetPolicyInputs(_userStore);
            return PersonPermissions.Create(_authorizationService, inputs);
        }
        catch (Exception exception)
        {
            LogComputeFailed(_logger, exception);
            return FixedPermissions.DenyAll;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The policy of the user of a request could not be computed; the request may see nothing.")]
    private static partial void LogComputeFailed(ILogger logger, Exception exception);
}
