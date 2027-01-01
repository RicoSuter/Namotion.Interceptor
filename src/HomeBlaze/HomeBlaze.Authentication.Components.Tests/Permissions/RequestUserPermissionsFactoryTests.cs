using System.Security.Claims;
using HomeBlaze.Authentication.Components.Tests.Permissions.TestGraph;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor.Registry;
using Xunit;

namespace HomeBlaze.Authentication.Components.Tests.Permissions;

/// <summary>
/// The permissions of a request outside a circuit are decided from the user the request authenticated, without the
/// authentication state of a circuit.
/// </summary>
public class RequestUserPermissionsFactoryTests
{
    [Fact]
    public async Task WhenTwoPeopleRequest_ThenEachRequestHasThePermissionsOfItsOwnUser()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName], anonymousRoles: []);
        var temperature = graph.Device.TryGetRegisteredSubject()!.TryGetProperty("Temperature")!;
        var factory = graph.Services.GetRequiredService<IRequestUserPermissionsFactory>();

        // Act
        var person = factory.Create(await graph.CreatePrincipalAsync(PermissionsTestGraph.TestUserName));
        var visitor = factory.Create(new ClaimsPrincipal(new ClaimsIdentity()));

        // Assert
        Assert.NotSame(person, visitor);
        Assert.True(person.CanRead(temperature));
        Assert.False(visitor.CanRead(temperature));
    }

    [Fact]
    public async Task WhenThePersonMustChangeTheirPassword_ThenTheirRequestReadsNothing()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName], anonymousRoles: []);
        var temperature = graph.Device.TryGetRegisteredSubject()!.TryGetProperty("Temperature")!;
        var factory = graph.Services.GetRequiredService<IRequestUserPermissionsFactory>();
        await graph.SetMustChangePasswordAsync(true);

        // Act
        var person = factory.Create(await graph.CreatePrincipalAsync(PermissionsTestGraph.TestUserName));

        // Assert
        Assert.Same(FixedPermissions.DenyAll, person);
        Assert.False(person.CanRead(temperature));
        Assert.False(person.CanRead(graph.Device));
    }

    [Fact]
    public async Task WhenThePersonRequestsTwice_ThenBothRequestsShareThePermissionsOfTheirRoles()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName], anonymousRoles: []);
        var factory = graph.Services.GetRequiredService<IRequestUserPermissionsFactory>();

        // Act
        var first = factory.Create(await graph.CreatePrincipalAsync(PermissionsTestGraph.TestUserName));
        var second = factory.Create(await graph.CreatePrincipalAsync(PermissionsTestGraph.TestUserName));

        // Assert
        Assert.Same(first, second);
    }

    [Fact]
    public async Task WhenTheSessionOfThePersonEnded_ThenTheirRequestReadsNothing()
    {
        // Arrange
        await using var graph = await PermissionsTestGraph.CreateAsync(roles: [BuiltInRoles.ReaderName], anonymousRoles: [BuiltInRoles.ReaderName]);
        var factory = graph.Services.GetRequiredService<IRequestUserPermissionsFactory>();
        var principal = await graph.CreatePrincipalAsync(PermissionsTestGraph.TestUserName);
        var before = factory.Create(principal);

        // Act
        await graph.SetLockedAsync(PermissionsTestGraph.TestUserName, true);
        await graph.SetLockedAsync(PermissionsTestGraph.TestUserName, false);
        var ended = factory.Create(principal);
        var started = factory.Create(await graph.CreatePrincipalAsync(PermissionsTestGraph.TestUserName));

        // Assert
        Assert.NotSame(FixedPermissions.DenyAll, before);
        Assert.Same(FixedPermissions.DenyAll, ended);
        Assert.NotSame(FixedPermissions.DenyAll, started);
    }
}
