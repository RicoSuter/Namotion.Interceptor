using HomeBlaze.Authentication.Data;
using HomeBlaze.Authentication.Internal;
using HomeBlaze.Authentication.Roles;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Namotion.Interceptor.Authorization;
using AuthorizationSubject = HomeBlaze.Authorization.Authorization;

namespace HomeBlaze.Authentication;

/// <summary>
/// Stores custom roles in the authentication database and projects them into <see cref="AuthorizationSubject.Roles"/>.
/// A change is validated against the roles of every principal: the users, and the principals in the graph (see
/// <see cref="IPrincipal"/>), and committed before the projection changes. Roles never make an administrator, so no change
/// of roles takes one away. Changes run one at a time, together with the changes of users, through the
/// <see cref="AuthorizationChangeGate"/>. Thread-safe.
/// </summary>
/// <remarks>
/// A rename is validated as if every principal had the new name. Users hold their roles by database row, so the rename
/// reaches them with the row. Every other principal, such as an agent, is validated, counted and renamed through the graph.
/// </remarks>
public sealed class RoleStore
{
    private static readonly UpperInvariantLookupNormalizer LookupNormalizer = new();

    private readonly IDbContextFactory<AuthenticationDbContext> _contextFactory;
    private readonly AuthorizationService _authorizationService;
    private readonly RootManager? _rootManager;
    private readonly Func<IEnumerable<PrincipalRoleSet>> _userRoleSets;
    private readonly AuthorizationProjection _projection;
    private readonly AuthorizationChangeGate _gate;

    // Replaced as a whole under _gate, never changed in place, so it is read without the gate.
    private volatile Dictionary<string, (AuthorizationRole Role, string Stamp)> _roles = new(StringComparer.Ordinal);

    /// <param name="contextFactory">Creates a context of the authentication database per operation.</param>
    /// <param name="authorizationService">Validates a change.</param>
    /// <param name="rootManager">
    /// Writes the configuration of a principal whose roles a rename changes; null where the host has no root manager, and
    /// a rename then names each principal it could not save.
    /// </param>
    /// <param name="userRoleSets">Gets the role names of every user.</param>
    /// <param name="projection">Shows the stored roles in the graph.</param>
    /// <param name="gate">Runs the changes of roles and users one at a time.</param>
    internal RoleStore(
        IDbContextFactory<AuthenticationDbContext> contextFactory,
        AuthorizationService authorizationService,
        RootManager? rootManager,
        Func<IEnumerable<PrincipalRoleSet>> userRoleSets,
        AuthorizationProjection projection,
        AuthorizationChangeGate gate)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        ArgumentNullException.ThrowIfNull(authorizationService);
        ArgumentNullException.ThrowIfNull(userRoleSets);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(gate);

        _contextFactory = contextFactory;
        _authorizationService = authorizationService;
        _rootManager = rootManager;
        _userRoleSets = userRoleSets;
        _projection = projection;
        _gate = gate;
    }

    /// <summary>The refusal of a change whose actor getter names no actor, see <see cref="SaveRoleAsActorAsync"/>.</summary>
    internal const string ActorRefusal = "Only a full administrator can manage roles.";

    /// <summary>Logs every committed change.</summary>
    internal AuthenticationEventLog EventLog { get; init; } = AuthenticationEventLog.Silent;

    /// <summary>
    /// Raised under the <see cref="AuthorizationChangeGate"/> once a rename is committed and projected, with the old and
    /// the new name, before the principals outside the database are renamed. Users already hold the new name in the
    /// database, through the role row.
    /// </summary>
    internal event Action<string, string>? RoleRenamed;

    /// <summary>Whether a built-in role or a stored custom role is named <paramref name="name"/>, compared ordinally.</summary>
    public bool RoleExists(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return BuiltInRoles.All.Any(role => string.Equals(role.Name, name, StringComparison.Ordinal)) || _roles.ContainsKey(name);
    }

    /// <summary>Gets every stored custom role.</summary>
    internal List<AuthorizationRole> GetCustomRoles() => [.. _roles.Values.Select(entry => entry.Role)];

    /// <summary>Loads the custom roles from the database and projects them.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var context = _contextFactory.CreateDbContext();
            var rows = await context.Roles.AsNoTracking().Where(role => !role.IsBuiltIn).ToListAsync(cancellationToken);
            var roles = new Dictionary<string, (AuthorizationRole Role, string Stamp)>(rows.Count, StringComparer.Ordinal);
            foreach (var row in rows)
            {
                if (row.Name is { } name)
                {
                    roles[name] = (RoleDefinition.Deserialize(row.Definition).ToRole(name), row.ConcurrencyStamp ?? string.Empty);
                }
            }

            Publish(roles);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Gets the stamp of the saved custom role named <paramref name="name"/>, or null when there is none.</summary>
    public string? GetConcurrencyStamp(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return _roles.TryGetValue(name, out var entry) ? entry.Stamp : null;
    }

    /// <summary>Saves <paramref name="role"/> as <see cref="IRoleStore.SaveRoleAsync"/> does, logged as changed by <paramref name="actor"/>.</summary>
    internal Task<RoleChangeResult> SaveRoleAsync(
        string? actor, string? originalName, AuthorizationRole role, string? concurrencyStamp, CancellationToken cancellationToken) =>
        SaveRoleCoreAsync(ToActorGetter(actor), originalName, role, concurrencyStamp, cancellationToken);

    /// <summary>
    /// Saves <paramref name="role"/> as <see cref="IRoleStore.SaveRoleAsync"/> does, logged as changed by the actor that
    /// <paramref name="getActor"/> names once no other change runs; refused with <see cref="ActorRefusal"/> when it names none.
    /// </summary>
    internal Task<RoleChangeResult> SaveRoleAsActorAsync(
        Func<string?> getActor, string? originalName, AuthorizationRole role, string? concurrencyStamp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getActor);

        return SaveRoleCoreAsync(getActor, originalName, role, concurrencyStamp, cancellationToken);
    }

    /// <summary>Renames the role as <see cref="IRoleStore.RenameRoleAsync"/> does, logged as changed by <paramref name="actor"/>.</summary>
    internal Task<RoleChangeResult> RenameRoleAsync(string? actor, string oldName, string newName, CancellationToken cancellationToken) =>
        RenameRoleCoreAsync(ToActorGetter(actor), oldName, newName, cancellationToken);

    /// <summary>Renames the role as <see cref="IRoleStore.RenameRoleAsync"/> does, with the actor as <see cref="SaveRoleAsActorAsync"/> takes it.</summary>
    internal Task<RoleChangeResult> RenameRoleAsActorAsync(Func<string?> getActor, string oldName, string newName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getActor);

        return RenameRoleCoreAsync(getActor, oldName, newName, cancellationToken);
    }

    /// <summary>Deletes the role as <see cref="IRoleStore.DeleteRoleAsync"/> does, logged as changed by <paramref name="actor"/>.</summary>
    internal Task<RoleChangeResult> DeleteRoleAsync(string? actor, string name, string? concurrencyStamp, CancellationToken cancellationToken) =>
        DeleteRoleCoreAsync(ToActorGetter(actor), name, concurrencyStamp, cancellationToken);

    /// <summary>Deletes the role as <see cref="IRoleStore.DeleteRoleAsync"/> does, with the actor as <see cref="SaveRoleAsActorAsync"/> takes it.</summary>
    internal Task<RoleChangeResult> DeleteRoleAsActorAsync(Func<string?> getActor, string name, string? concurrencyStamp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(getActor);

        return DeleteRoleCoreAsync(getActor, name, concurrencyStamp, cancellationToken);
    }

    // A null getter changes as nobody and refuses nothing.
    private static Func<string?>? ToActorGetter(string? actor) => actor is null ? null : () => actor;

    // The caller holds _gate, so that the actor is decided on the users and roles the change commits against. False when
    // getActor names no actor.
    private static bool TryGetActor(Func<string?>? getActor, out string? actor)
    {
        actor = getActor?.Invoke();
        return getActor is null || actor is not null;
    }

    private async Task<RoleChangeResult> SaveRoleCoreAsync(
        Func<string?>? getActor, string? originalName, AuthorizationRole role, string? concurrencyStamp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(role);

        if (AuthorizationService.GetRoleNameError(role.Name) is { } nameError)
        {
            return new RoleChangeResult(false, nameError);
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            return TryGetActor(getActor, out var actor)
                ? await SaveCoreAsync(actor, originalName, role, concurrencyStamp, cancellationToken)
                : new RoleChangeResult(false, ActorRefusal);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<RoleChangeResult> RenameRoleCoreAsync(Func<string?>? getActor, string oldName, string newName, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(oldName);
        ArgumentNullException.ThrowIfNull(newName);

        if (AuthorizationService.GetRoleNameError(newName) is { } nameError)
        {
            return new RoleChangeResult(false, nameError);
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!TryGetActor(getActor, out var actor))
            {
                return new RoleChangeResult(false, ActorRefusal);
            }

            if (!_roles.TryGetValue(oldName, out var stored))
            {
                return new RoleChangeResult(false, $"The role '{oldName}' no longer exists.");
            }

            return await SaveCoreAsync(actor, oldName, stored.Role with { Name = newName }, stored.Stamp, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<RoleChangeResult> DeleteRoleCoreAsync(Func<string?>? getActor, string name, string? concurrencyStamp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!TryGetActor(getActor, out var actor))
            {
                return new RoleChangeResult(false, ActorRefusal);
            }

            var roles = _roles;
            if (!roles.TryGetValue(name, out var loaded) || loaded.Stamp != concurrencyStamp)
            {
                return new RoleChangeResult(false, GetChangedMessage(name));
            }

            if (_authorizationService.GetPrincipalsNaming(name).Count > 0 ||
                _userRoleSets().Any(roleSet => roleSet.RoleNames.Contains(name, StringComparer.Ordinal)))
            {
                return new RoleChangeResult(false, $"The role '{name}' is used by users, agents or automations; remove it from them first.");
            }

            var updated = new Dictionary<string, (AuthorizationRole Role, string Stamp)>(roles, StringComparer.Ordinal);
            updated.Remove(name);
            var current = roles.Values.Select(entry => entry.Role).ToList();
            var candidate = updated.Values.Select(entry => entry.Role).ToList();
            var validationError = _authorizationService.ValidateRoles(current, candidate, GetPrincipalRoleSets());
            if (validationError is not null)
            {
                return new RoleChangeResult(false, validationError);
            }

            await using (var context = _contextFactory.CreateDbContext())
            {
                var normalizedName = Normalize(name);
                var row = await context.Roles.SingleOrDefaultAsync(r => r.NormalizedName == normalizedName && !r.IsBuiltIn, cancellationToken);
                if (row is null || row.ConcurrencyStamp != concurrencyStamp)
                {
                    return new RoleChangeResult(false, GetChangedMessage(name));
                }

                context.Roles.Remove(row);
                await context.SaveChangesAsync(cancellationToken);
            }

            Publish(updated);
            EventLog.RoleDeleted(name, actor);
            return new RoleChangeResult(true, null);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new RoleChangeResult(false, GetChangedMessage(name));
        }
        finally
        {
            _gate.Release();
        }
    }

    // The caller holds _gate.
    private async Task<RoleChangeResult> SaveCoreAsync(
        string? actor, string? originalName, AuthorizationRole role, string? concurrencyStamp, CancellationToken cancellationToken)
    {
        try
        {
            var roles = _roles;
            var renamedFrom = originalName is not null && !string.Equals(originalName, role.Name, StringComparison.Ordinal)
                ? originalName
                : null;
            if (GetSaveError(roles, originalName, role, concurrencyStamp, renamedFrom) is { } error)
            {
                return new RoleChangeResult(false, error);
            }

            var changes = GetChanges(roles, originalName, role, renamedFrom);
            if (ValidateChanges(roles, changes, renamedFrom, role.Name) is { } validationError)
            {
                return new RoleChangeResult(false, validationError);
            }

            var (stamps, changedRoleName) = await WriteChangesAsync(roles, changes, cancellationToken);
            if (stamps is null)
            {
                return new RoleChangeResult(false, GetChangedMessage(changedRoleName!));
            }

            // Committed: the projection is built from what was written, and what follows must not be canceled. The users
            // hold the new name before the roles are projected, so that the policies compiled after the projection, which
            // open circuits follow, find the renamed role under the name their users hold.
            var usersWarning = renamedFrom is null ? null : RaiseRoleRenamed(renamedFrom, role.Name);
            Publish(ApplyChanges(roles, changes, stamps));
            EventLog.RoleSaved(role.Name, originalName, renamedFrom, actor);

            var principalsWarning = renamedFrom is null ? null : await RenamePrincipalsAsync(renamedFrom, role.Name);
            return new RoleChangeResult(true, null, JoinWarnings(usersWarning, principalsWarning), stamps[role.Name]);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new RoleChangeResult(false, GetChangedMessage(originalName ?? role.Name));
        }
    }

    private static string GetChangedMessage(string name) => $"The role '{name}' changed since you opened it.";

    // Identity's default normalizer, as the user manager finds roles by this name when it assigns them.
    private static string Normalize(string name) => LookupNormalizer.NormalizeName(name);

    private static string? GetSaveError(
        Dictionary<string, (AuthorizationRole Role, string Stamp)> roles,
        string? originalName,
        AuthorizationRole role,
        string? concurrencyStamp,
        string? renamedFrom)
    {
        if (originalName is not null && (!roles.TryGetValue(originalName, out var loaded) || loaded.Stamp != concurrencyStamp))
        {
            return GetChangedMessage(originalName);
        }

        return (originalName is null || renamedFrom is not null) && roles.ContainsKey(role.Name)
            ? $"A role named '{role.Name}' already exists."
            : null;
    }

    private static Dictionary<string, (AuthorizationRole Role, string Stamp)> ApplyChanges(
        Dictionary<string, (AuthorizationRole Role, string Stamp)> roles,
        List<(string? OriginalName, AuthorizationRole Role)> changes,
        Dictionary<string, string>? stamps)
    {
        var updated = new Dictionary<string, (AuthorizationRole Role, string Stamp)>(roles, StringComparer.Ordinal);
        foreach (var (originalName, _) in changes)
        {
            if (originalName is not null)
            {
                updated.Remove(originalName);
            }
        }

        foreach (var (_, role) in changes)
        {
            updated[role.Name] = (role, stamps?[role.Name] ?? string.Empty);
        }

        return updated;
    }

    private string? ValidateChanges(
        Dictionary<string, (AuthorizationRole Role, string Stamp)> roles,
        List<(string? OriginalName, AuthorizationRole Role)> changes,
        string? renamedFrom,
        string savedName)
    {
        var current = roles.Values.Select(entry => entry.Role).ToList();
        var candidate = ApplyChanges(roles, changes, stamps: null).Values.Select(entry => entry.Role).ToList();
        var principalRoleSets = GetPrincipalRoleSets();
        var error = renamedFrom is null
            ? _authorizationService.ValidateRoles(current, candidate, principalRoleSets)
            : _authorizationService.ValidateRoles(current, candidate, principalRoleSets, renamedFrom, savedName);

        // Also when nobody holds the role, which breaks no principal.
        return error ?? _authorizationService.GetRoleError(savedName, candidate);
    }

    // The saved role and, for a rename, every other custom role whose includes name the old name, with the new name.
    private static List<(string? OriginalName, AuthorizationRole Role)> GetChanges(
        Dictionary<string, (AuthorizationRole Role, string Stamp)> roles,
        string? originalName,
        AuthorizationRole role,
        string? renamedFrom)
    {
        var changes = new List<(string? OriginalName, AuthorizationRole Role)> { (originalName, role) };
        if (renamedFrom is null)
        {
            return changes;
        }

        foreach (var (name, (existing, _)) in roles)
        {
            if (!string.Equals(name, renamedFrom, StringComparison.Ordinal) &&
                existing.Includes.Contains(renamedFrom, StringComparer.Ordinal))
            {
                var includes = existing.Includes
                    .Select(include => string.Equals(include, renamedFrom, StringComparison.Ordinal) ? role.Name : include);
                changes.Add((name, existing with { Includes = [.. includes] }));
            }
        }

        return changes;
    }

    // Writes every change in one transaction and returns the new stamps by name, or nothing and the name of the first
    // stored role that is not the one loaded with its stamp, or is gone.
    private async Task<(Dictionary<string, string>? Stamps, string? ChangedRoleName)> WriteChangesAsync(
        Dictionary<string, (AuthorizationRole Role, string Stamp)> roles,
        List<(string? OriginalName, AuthorizationRole Role)> changes,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory.CreateDbContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var stamps = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (originalName, role) in changes)
        {
            ApplicationRole row;
            if (originalName is null)
            {
                row = new ApplicationRole();
                context.Roles.Add(row);
            }
            else
            {
                var normalizedOriginalName = Normalize(originalName);
                var existing = await context.Roles.SingleOrDefaultAsync(r => r.NormalizedName == normalizedOriginalName && !r.IsBuiltIn, cancellationToken);
                if (existing is null || existing.ConcurrencyStamp != roles[originalName].Stamp)
                {
                    return (null, originalName);
                }

                row = existing;
            }

            row.Name = role.Name;
            row.NormalizedName = Normalize(role.Name);
            row.Definition = RoleDefinition.From(role).Serialize();
            row.ConcurrencyStamp = Guid.NewGuid().ToString();
            stamps[role.Name] = row.ConcurrencyStamp;
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (stamps, null);
    }

    private static string? JoinWarnings(string? first, string? second) =>
        first is null || second is null ? first ?? second : $"{first} {second}";

    // The caller holds _gate. A failing handler is logged and returned as a warning, so that the committed rename is
    // still projected.
    private string? RaiseRoleRenamed(string oldName, string newName)
    {
        try
        {
            RoleRenamed?.Invoke(oldName, newName);
            return null;
        }
        catch (Exception exception)
        {
            EventLog.RoleRenamedHandlerFailed(exception);
            return $"The role was renamed to '{newName}', but the users may show '{oldName}' until the next start: {exception.Message}";
        }
    }

    // Returns what could not be saved, after trying every principal; the role is already renamed in the database.
    private async Task<string?> RenamePrincipalsAsync(string oldName, string newName)
    {
        var errors = await GraphPrincipals.RenameRoleAsync(_authorizationService.GetPrincipalsNaming(oldName), oldName, newName, _rootManager);
        return errors is null
            ? null
            : $"The role was renamed to '{newName}' and the principals use the new name, but it could not be saved everywhere: " +
              $"{string.Join(" ", errors)} Their saved configuration may still name '{oldName}', which applies after a restart.";
    }

    // The caller holds _gate. Projected before the stamps are published: an editor that reads a new stamp then finds the
    // role it loaded replaced, and one that reads an old stamp is refused as changed. Ordered by name, so the order of
    // the roles does not depend on the order of the changes.
    private void Publish(Dictionary<string, (AuthorizationRole Role, string Stamp)> roles)
    {
        _projection.SetRoles([.. roles.Values.Select(entry => entry.Role).OrderBy(role => role.Name, StringComparer.Ordinal)]);
        _roles = roles;
    }

    private List<PrincipalRoleSet> GetPrincipalRoleSets() =>
        _authorizationService.GetPrincipals()
            .Select(principal => new PrincipalRoleSet(GraphPrincipals.GetName(principal), principal.Roles))
            .Concat(_userRoleSets())
            .ToList();
}
