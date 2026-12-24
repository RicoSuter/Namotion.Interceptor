using System.Text.Json;

namespace Namotion.Interceptor.Authorization.Tests.Roles;

public class RoleJsonTests
{
    private static readonly AuthorizationRole Role = new()
    {
        Name = "LightOperator",
        Includes = ["FullReader"],
        Deny = [new PermissionRule { Paths = ["Rooms[Bedroom]"], Actions = [PermissionAction.Write, new PermissionAction("execute")] }]
    };

    [Fact]
    public void WhenARoleIsStoredWithStrictOptions_ThenItRoundTrips()
    {
        // Act
        var json = JsonSerializer.Serialize(Role, JsonSerializerOptions.Strict);
        var roundTrip = JsonSerializer.Deserialize<AuthorizationRole>(json, JsonSerializerOptions.Strict);

        // Assert
        Assert.Equal(Role, roundTrip);
    }

    [Theory]
    [InlineData("""{ "Deny": [] }""")]
    [InlineData("""{ "Name": "Op", "Denny": [] }""")]
    [InlineData("""{ "Name": "Op", "deny": [] }""")]
    [InlineData("""{ "Name": "Op", "Deny": null }""")]
    [InlineData("""{ "Name": "Op", "Deny": [{ "Actions": ["read"] }], "Deny": [] }""")]
    [InlineData("""{ "Name": "Op", "Deny": [{ "Paths": ["Home"], "Paths": [], "Actions": ["read"] }] }""")]
    public void WhenAStoredRoleHasNoNameOrAnUnknownNullOrRepeatedProperty_ThenReadingWithStrictOptionsThrows(string json)
    {
        // Act & Assert
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<AuthorizationRole>(json, JsonSerializerOptions.Strict));
    }

    [Fact]
    public void WhenARoleIsReadWithSourceGeneration_ThenMissingListsAreEmptyAndUnknownPropertiesAreRejected()
    {
        // Act
        var empty = JsonSerializer.Deserialize("""{ "name": "Reader" }""", RoleJsonContext.Default.AuthorizationRole);
        var roundTrip = JsonSerializer.Deserialize(
            JsonSerializer.Serialize(Role, RoleJsonContext.Default.AuthorizationRole), RoleJsonContext.Default.AuthorizationRole);

        // Assert
        Assert.Equal(new AuthorizationRole { Name = "Reader" }, empty);
        Assert.Equal(Role, roundTrip);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""{ "name": "Op", "denny": [] }""", RoleJsonContext.Default.AuthorizationRole));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("""{ "name": "Op", "deny": [{ "path": [] }] }""", RoleJsonContext.Default.AuthorizationRole));
    }

    [Fact]
    public void WhenARoleIsCreatedWithDefaultLists_ThenTheListsAreEmpty()
    {
        // Act
        var role = new AuthorizationRole { Name = "Reader", Includes = default, Allow = default, Deny = default };

        // Assert
        Assert.True(role.Includes.IsEmpty);
        Assert.True(role.Allow.IsEmpty);
        Assert.True(role.Deny.IsEmpty);
    }
}
