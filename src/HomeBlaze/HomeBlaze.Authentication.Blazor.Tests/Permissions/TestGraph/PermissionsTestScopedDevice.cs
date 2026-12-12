using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authentication.Blazor.Tests.Permissions.TestGraph;

/// <summary>A device that shares one member, also one that does not exist yet, only with the holders of its roles.</summary>
[InterceptorSubject]
public partial class PermissionsTestScopedDevice : IRoleScopedSubject
{
    [State]
    public partial double Temperature { get; set; }

    [Configuration]
    public partial string? Host { get; set; }

    /// <summary>The name of the member that is shared only with the holders of <see cref="ScopeRoles"/>.</summary>
    public string? ScopedMemberName { get; init; }

    public IReadOnlyCollection<string> ScopeRoles { get; init; } = [];

    public bool IsRoleScoped(string memberName) => memberName == ScopedMemberName;
}
