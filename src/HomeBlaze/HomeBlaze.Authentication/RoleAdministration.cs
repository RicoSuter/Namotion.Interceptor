using HomeBlaze.Authorization;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authentication;

/// <summary>
/// The role changes of the person whose user id <c>getActingUserId</c> gives once the change runs: the changes of the
/// <see cref="RoleStore"/>, logged as made by that person. Refuses every change unless it gives the id of a full
/// administrator with an active account who need not change their password. Thread-safe.
/// </summary>
public sealed class RoleAdministration : IRoleStore
{
    private readonly RoleStore _roleStore;
    private readonly UserStore _userStore;
    private readonly Func<string?> _getActingUserId;

    /// <param name="roleStore">Checks and commits the changes.</param>
    /// <param name="userStore">Decides whether the acting person is a full administrator and names them in the log.</param>
    /// <param name="getActingUserId">Gets the user id of the acting person, or null when nobody may act.</param>
    public RoleAdministration(RoleStore roleStore, UserStore userStore, Func<string?> getActingUserId)
    {
        ArgumentNullException.ThrowIfNull(roleStore);
        ArgumentNullException.ThrowIfNull(userStore);
        ArgumentNullException.ThrowIfNull(getActingUserId);

        _roleStore = roleStore;
        _userStore = userStore;
        _getActingUserId = getActingUserId;
    }

    /// <inheritdoc />
    public Task<RoleChangeResult> SaveRoleAsync(string? originalName, AuthorizationRole role, string? concurrencyStamp, CancellationToken cancellationToken) =>
        _roleStore.SaveRoleAsActorAsync(GetActor, originalName, role, concurrencyStamp, cancellationToken);

    /// <inheritdoc />
    public Task<RoleChangeResult> RenameRoleAsync(string oldName, string newName, CancellationToken cancellationToken) =>
        _roleStore.RenameRoleAsActorAsync(GetActor, oldName, newName, cancellationToken);

    /// <inheritdoc />
    public Task<RoleChangeResult> DeleteRoleAsync(string name, string? concurrencyStamp, CancellationToken cancellationToken) =>
        _roleStore.DeleteRoleAsActorAsync(GetActor, name, concurrencyStamp, cancellationToken);

    /// <inheritdoc />
    public string? GetConcurrencyStamp(string name) => _roleStore.GetConcurrencyStamp(name);

    private string? GetActor() => _getActingUserId() is { } actingUserId ? _userStore.GetAdministratorName(actingUserId) : null;
}
