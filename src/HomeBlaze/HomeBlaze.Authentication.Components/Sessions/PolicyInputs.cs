using HomeBlaze.Authorization;

namespace HomeBlaze.Authentication.Components.Sessions;

/// <summary>
/// What the policy of one identity is decided from, read together so that they never belong to different people or states
/// of the user store.
/// </summary>
/// <param name="Roles">The roles held now, see <see cref="UserIdentity.GetRoles"/>.</param>
/// <param name="Kind">The kind of the principal.</param>
/// <param name="IsAdministrator">
/// Whether the identity is a signed-in person whom the user store holds as an administrator now; never true for a visitor.
/// </param>
/// <param name="MustChangePassword">Whether the signed-in person must change their password before they may see or do anything.</param>
internal readonly record struct PolicyInputs(IReadOnlyCollection<string> Roles, PrincipalKind Kind, bool IsAdministrator, bool MustChangePassword);
