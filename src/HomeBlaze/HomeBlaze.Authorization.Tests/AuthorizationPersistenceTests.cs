using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Paths;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class AuthorizationPersistenceTests
{
    private static readonly PermissionAction Execute = new("execute");

    private readonly ConfigurableSubjectSerializer _serializer;

    public AuthorizationPersistenceTests()
    {
        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(Authorization).Assembly);
        _serializer = new ConfigurableSubjectSerializer(typeProvider, new ServiceCollection().BuildServiceProvider());
    }

    [Fact]
    public void WhenAnAuthorizationWithRolesIsSerializedAndLoaded_ThenTheRulesRoundTrip()
    {
        // Arrange
        var context = TestContext.Create();
        var role = CreateRole(context);
        var authorization = new Authorization(context)
        {
            Roles = new Dictionary<string, Role> { ["myrole"] = role }
        };

        // Act
        var json = _serializer.Serialize(authorization);
        var loaded = Assert.IsType<Authorization>(_serializer.Deserialize(json));

        // Assert
        var loadedRole = Assert.Single(loaded.Roles);
        Assert.Equal("myrole", loadedRole.Key);
        Assert.Equal(role.Includes, loadedRole.Value.Includes);
        Assert.Equal(role.Allow, loadedRole.Value.Allow);
        Assert.Equal(role.Deny, loadedRole.Value.Deny);
    }

    [Fact]
    public void WhenAnAuthorizationIsSerialized_ThenRolesAreKeyedByNameWithRulesAsObjectsAndActionsAsNames()
    {
        // Arrange
        var context = TestContext.Create();
        var authorization = new Authorization(context)
        {
            Roles = new Dictionary<string, Role> { ["myrole"] = CreateRole(context) }
        };

        // Act
        var json = _serializer.Serialize(authorization);

        // Assert
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(typeof(Authorization).FullName, root.GetProperty("$type").GetString());
        Assert.False(root.TryGetProperty("status", out _));

        var role = root.GetProperty("roles").GetProperty("myrole");
        Assert.Equal([BuiltInRoles.ReaderName], role.GetProperty("includes").EnumerateArray().Select(element => element.GetString()));
        Assert.False(role.TryGetProperty("status", out _));
        Assert.False(role.TryGetProperty("warning", out _));

        var allow = Assert.Single(role.GetProperty("allow").EnumerateArray().ToArray());
        Assert.Equal(["Home/**/TurnOn", "Home/**/Brightness"], allow.GetProperty("paths").EnumerateArray().Select(element => element.GetString()));
        Assert.Equal(["read", "execute"], allow.GetProperty("actions").EnumerateArray().Select(element => element.GetString()));

        var deny = Assert.Single(role.GetProperty("deny").EnumerateArray().ToArray());
        Assert.Equal("""{"paths":["Home/Bedroom"],"types":[],"tags":[],"actions":["write"]}""", JsonSerializer.Serialize(deny));
    }

    [Theory]
    [InlineData("""{ "path": ["Home/**"], "actions": ["read"] }""")]
    [InlineData("""{ "paths": null, "actions": ["read"] }""")]
    [InlineData("""{ "paths": ["Home/**"], "paths": [], "actions": ["read"] }""")]
    public void WhenASelectorOfARuleIsMisspelledNullOrRepeated_ThenTheRoleIsNotLoadedWithoutTheRule(string rule)
    {
        // Arrange
        var json = $$"""{ "$type": "{{typeof(Authorization).FullName}}", "roles": { "myrole": { "deny": [ {{rule}} ] } } }""";

        // Act
        var loaded = Assert.IsType<Authorization>(_serializer.Deserialize(json));

        // Assert
        Assert.Empty(loaded.Roles);
    }

    [Fact]
    public void WhenRolesAreInlinePaths_ThenARoleResolvesAtTheAuthorizationPathAndItsName()
    {
        // Arrange
        var context = TestContext.Create();
        var role = CreateRole(context);
        var root = new TestRoot(context)
        {
            Children = new Dictionary<string, IInterceptorSubject>
            {
                ["Authorization"] = new Authorization(context)
                {
                    Roles = new Dictionary<string, Role> { ["myrole"] = role }
                }
            }
        };
        var resolver = new SubjectPathResolver(context, () => root);

        // Act
        var resolved = resolver.ResolveSubject("/Authorization/myrole", PathStyle.Canonical);
        var resolvedByRegistry = new DefaultPathProvider('/').TryGetSubjectFromPath(root.TryGetRegisteredSubject()!, "/Authorization/myrole");
        var path = resolver.GetPath(role, PathStyle.Canonical);

        // Assert
        Assert.Same(role, resolved);
        Assert.Same(role, resolvedByRegistry?.Subject);
        Assert.Equal("/Authorization/myrole", path);
    }

    private static Role CreateRole(IInterceptorSubjectContext context) =>
        new(context)
        {
            Includes = [BuiltInRoles.ReaderName],
            Allow =
            [
                new PermissionRule
                {
                    Paths = ["Home/**/TurnOn", "Home/**/Brightness"],
                    Types = ["Devices.ILight"],
                    Tags = ["state"],
                    Actions = [PermissionAction.Read, Execute]
                }
            ],
            Deny =
            [
                new PermissionRule
                {
                    Paths = ["Home/Bedroom"],
                    Actions = [PermissionAction.Write]
                }
            ]
        };
}
