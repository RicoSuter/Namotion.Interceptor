using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authorization.Components.Tests;

/// <summary>
/// A role store that records every save and returns <see cref="Result"/>, with the new stamp when it succeeded; a
/// successful change is applied to the roles of the authorization with <see cref="Authorization.ReplaceRoles"/>,
/// keeping their order.
/// </summary>
internal sealed class FakeRoleStore(Authorization target) : IRoleStore
{
    /// <summary>The stamp of every role.</summary>
    public string? Stamp { get; set; } = "stamp";

    /// <summary>The stamp of every role after a successful change, or null to keep <see cref="Stamp"/>.</summary>
    public string? StampAfterChange { get; set; }

    /// <summary>The result of every change.</summary>
    public RoleChangeResult Result { get; set; } = new(true, null);

    public List<(string? OriginalName, AuthorizationRole Role, string? Stamp)> Saves { get; } = [];

    public string? GetConcurrencyStamp(string name) => Stamp;

    public Task<RoleChangeResult> SaveRoleAsync(string? originalName, AuthorizationRole role, string? concurrencyStamp, CancellationToken cancellationToken)
    {
        Saves.Add((originalName, role, concurrencyStamp));
        if (!Result.Succeeded)
        {
            return Task.FromResult(Result);
        }

        Apply(originalName, role);
        Stamp = StampAfterChange ?? Stamp;
        return Task.FromResult(Result with { ConcurrencyStamp = Stamp });
    }

    public Task<RoleChangeResult> RenameRoleAsync(string oldName, string newName, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<RoleChangeResult> DeleteRoleAsync(string name, string? concurrencyStamp, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    /// <summary>Replaces the role named <paramref name="originalName"/> with <paramref name="role"/>, or adds it when the name is null.</summary>
    public void Apply(string? originalName, AuthorizationRole role)
    {
        var roles = GetRoles();
        var index = originalName is null ? -1 : roles.FindIndex(existing => string.Equals(existing.Name, originalName, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            roles[index] = role;
        }
        else
        {
            roles.Add(role);
        }

        target.ReplaceRoles(roles);
    }

    private List<AuthorizationRole> GetRoles() =>
        target.Roles
            .Select(entry => new AuthorizationRole { Name = entry.Key, Includes = [.. entry.Value.Includes], Allow = [.. entry.Value.Allow], Deny = [.. entry.Value.Deny] })
            .ToList();
}
