namespace HomeBlaze.Authentication.Users;

/// <summary>The user being changed, with the roles assigned to them.</summary>
internal sealed record UserTarget(string UserId, bool IsBuiltIn, IReadOnlyCollection<string> Roles);
