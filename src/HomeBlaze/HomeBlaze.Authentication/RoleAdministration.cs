using HomeBlaze.Authorization;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authentication;

/// <summary>
/// The role changes of the person whose user id <c>getActingUserId</c> gives at the time of each call: the changes of the
/// <see cref="RoleStore"/>, logged as made by that person. Thread-safe.
/// </summary>
public sealed class RoleAdministration : IRoleStore
{
    private readonly RoleStore _roleStore;
    private readonly UserStore _userStore;
    private readonly Func<string?> _getActingUserId;

    /// <param name="roleStore">Checks and commits the changes.</param>
    /// <param name="userStore">Names the acting person in the log.</param>
    /// <param name="getActingUserId">Gets the user id of the acting person, or null when nobody is signed in.</param>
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
        _roleStore.SaveRoleAsync(GetActor(), originalName, role, concurrencyStamp, cancellationToken);

    /// <inheritdoc />
    public Task<RoleChangeResult> RenameRoleAsync(string oldName, string newName, CancellationToken cancellationToken) =>
        _roleStore.RenameRoleAsync(GetActor(), oldName, newName, cancellationToken);

    /// <inheritdoc />
    public Task<RoleChangeResult> DeleteRoleAsync(string name, string? concurrencyStamp, CancellationToken cancellationToken) =>
        _roleStore.DeleteRoleAsync(GetActor(), name, concurrencyStamp, cancellationToken);

    /// <inheritdoc />
    public string? GetConcurrencyStamp(string name) => _roleStore.GetConcurrencyStamp(name);

    private string? GetActor() => _getActingUserId() is { } actingUserId ? _userStore.GetActorName(actingUserId) : null;
}
