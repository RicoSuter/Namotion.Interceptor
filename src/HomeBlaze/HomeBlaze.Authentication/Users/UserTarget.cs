namespace HomeBlaze.Authentication.Users;

/// <summary>
/// The user being changed, whether they are a person with the administrator setting as stored, locked or not, and the roles
/// assigned to them.
/// </summary>
internal sealed record UserTarget(string UserId, bool IsBuiltIn, bool IsAdministrator, IReadOnlyCollection<string> Roles);
