using System.Collections.ObjectModel;
using HomeBlaze.Authorization;

namespace HomeBlaze.Authentication.Internal;

/// <summary>
/// A change of an existing user; <see cref="Roles"/> are normalized, see <see cref="NormalizeRoles"/>, and
/// <see cref="DisplayName"/> too, see <see cref="NameRules.NormalizeDisplayName"/>.
/// </summary>
internal readonly record struct UserChange(UserAction Action, ReadOnlyCollection<string>? Roles = null, string? DisplayName = null)
{
    public static UserChange SetDisplayName(string? displayName) =>
        new(UserAction.SetDisplayName, DisplayName: NameRules.NormalizeDisplayName(displayName));

    public static UserChange SetRoles(IReadOnlyCollection<string> roles) => new(UserAction.SetRoles, Roles: NormalizeRoles(roles));

    /// <summary>Gets <paramref name="roles"/> without duplicates, ordered like a load, so that the state matches what the database returns.</summary>
    public static ReadOnlyCollection<string> NormalizeRoles(IReadOnlyCollection<string> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);

        return Array.AsReadOnly(roles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
    }
}
