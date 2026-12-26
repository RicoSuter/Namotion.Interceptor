using System.Text.Json;

namespace Namotion.Interceptor.Authorization.Tests.Rules;

public class PermissionRuleJsonTests
{
    [Fact]
    public void WhenARuleIsSerialized_ThenItRoundTripsWithActionsAsNames()
    {
        // Arrange
        var rule = new PermissionRule { Paths = ["Home/Kitchen", "Line/Machines[*]"], Actions = [PermissionAction.Read, new PermissionAction("execute")] };

        // Act
        var json = JsonSerializer.Serialize(rule, JsonSerializerOptions.Web);
        var roundTrip = JsonSerializer.Deserialize<PermissionRule>(json, JsonSerializerOptions.Web);

        // Assert
        Assert.Equal("""{"paths":["Home/Kitchen","Line/Machines[*]"],"types":[],"tags":[],"actions":["read","execute"]}""", json);
        Assert.Equal(rule, roundTrip);
    }

    [Theory]
    [InlineData("""{ "path": ["Home"], "actions": ["read"] }""")]
    [InlineData("""{ "paths": null, "actions": ["read"] }""")]
    [InlineData("""{ "types": null, "actions": ["read"] }""")]
    [InlineData("""{ "tags": null, "actions": ["read"] }""")]
    [InlineData("""{ "actions": null }""")]
    [InlineData("""{ "paths": "Home", "actions": ["read"] }""")]
    [InlineData("""{ "actions": [""] }""")]
    public void WhenASelectorIsUnknownOrNoArray_ThenReadingThrows(string json)
    {
        // Act & Assert
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PermissionRule>(json, JsonSerializerOptions.Web));
    }

    [Fact]
    public void WhenASelectorItemIsNull_ThenTheRuleFailsToCompile()
    {
        // Arrange
        var rule = JsonSerializer.Deserialize<PermissionRule>("""{ "paths": [null], "actions": ["read"] }""", JsonSerializerOptions.Web)!;

        // Act & Assert
        Assert.Throws<AuthorizationException>(() => Policies.Compile(Policies.Role("Reader", deny: [rule])));
    }

    [Fact]
    public void WhenARuleIsCreatedWithDefaultLists_ThenTheListsAreEmpty()
    {
        // Act
        var rule = new PermissionRule { Paths = default, Types = default, Tags = default, Actions = default };
        var copy = rule with { Tags = default };

        // Assert
        Assert.True(rule.Paths.IsEmpty);
        Assert.True(rule.Types.IsEmpty);
        Assert.True(rule.Tags.IsEmpty);
        Assert.True(rule.Actions.IsEmpty);
        Assert.True(copy.Tags.IsEmpty);
    }
}
