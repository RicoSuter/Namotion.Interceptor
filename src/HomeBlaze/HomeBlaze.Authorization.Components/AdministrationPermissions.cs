using HomeBlaze.Authorization.Abstractions;

namespace HomeBlaze.Authorization.Components;

/// <summary>Whether the viewer may administer the members that the role and user editors change.</summary>
internal static class AdministrationPermissions
{
    /// <summary>
    /// Gets whether the viewer may add, rename, remove and change the roles of <paramref name="authorization"/>: administer
    /// its <see cref="Authorization.Roles"/>, which the role store replaces on every change. False when it is null or not
    /// registered.
    /// </summary>
    public static bool CanAdministerRoles(this IUserPermissions permissions, Authorization? authorization) =>
        authorization is not null && permissions.CanAdminister(authorization, nameof(Authorization.Roles));
}
