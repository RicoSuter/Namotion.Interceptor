using HomeBlaze.Authorization;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authentication;

/// <summary>
/// The role changes of the person whose user id <c>getActingUserId</c> gives at the time of each call: the changes of the
/// <see cref="RoleStore"/>, logged as made by that person; while it gives null, every change is refused. Thread-safe.
/// </summary>
public sealed class RoleAdministration : IRoleStore
{
    private static readonly Task<RoleChangeResult> ActorRefusal =
        Task.FromResult(new RoleChangeResult(false, "Only a signed-in person with an active account can manage roles."));

    private readonly RoleStore _roleStore;
    private readonly UserStore _userStore;
    private readonly Func<string?> _getActingUserId;

    /// <param name="roleStore">Checks and commits the changes.</param>
    /// <param name="userStore">Names the acting person in the log.</param>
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
        GetActor() is { } actor ? _roleStore.SaveRoleAsync(actor, originalName, role, concurrencyStamp, cancellationToken) : ActorRefusal;

    /// <inheritdoc />
    public Task<RoleChangeResult> RenameRoleAsync(string oldName, string newName, CancellationToken cancellationToken) =>
        GetActor() is { } actor ? _roleStore.RenameRoleAsync(actor, oldName, newName, cancellationToken) : ActorRefusal;

    /// <inheritdoc />
    public Task<RoleChangeResult> DeleteRoleAsync(string name, string? concurrencyStamp, CancellationToken cancellationToken) =>
        GetActor() is { } actor ? _roleStore.DeleteRoleAsync(actor, name, concurrencyStamp, cancellationToken) : ActorRefusal;

    /// <inheritdoc />
    public string? GetConcurrencyStamp(string name) => _roleStore.GetConcurrencyStamp(name);

    private string? GetActor() => _getActingUserId() is { } actingUserId ? _userStore.GetActorName(actingUserId) : null;
}
