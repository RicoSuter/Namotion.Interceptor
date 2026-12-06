using System.Linq;
using static Namotion.Interceptor.Authorization.Tests.Policies;

namespace Namotion.Interceptor.Authorization.Tests;

public class SelectorValidationTests
{
    [Theory]
    [InlineData("path", "**/Password ")]
    [InlineData("path", " **/Password")]
    [InlineData("path", "**/Pass\u200Bword")]
    [InlineData("path", "**/Pass\u0007word")]
    [InlineData("path", "\u200BWifi/**")]
    [InlineData("type", "Light ")]
    [InlineData("type", " Light")]
    [InlineData("type", "Li\u200Bght")]
    [InlineData("tag", "secret ")]
    [InlineData("tag", " secret")]
    [InlineData("tag", "sec\u200Bret")]
    [InlineData("role", "System ")]
    [InlineData("role", " Admin")]
    [InlineData("role", "Ad\u200Bmin")]
    [InlineData("include", "Base ")]
    [InlineData("include", " Base")]
    [InlineData("include", "Ba\u200Bse")]
    [InlineData("action", "execute ")]
    [InlineData("action", " execute")]
    [InlineData("action", "exe\u200Bcute")]
    [InlineData("known tag", "state ")]
    [InlineData("known tag", "st\u200Bate")]
    public void WhenANameOrSelectorHasOuterWhitespaceOrAnInvisibleCharacter_ThenItIsRejectedNamingIt(string place, string value)
    {
        // Arrange
        Action create = place switch
        {
            "path" => () => Compile(Role("Reader", deny: [Rule([PermissionAction.Read], paths: [value])])),
            "type" => () => Compile(Role("Reader", deny: [Rule([PermissionAction.Read], types: [value])])),
            "tag" => () => Compile(Role("Reader", deny: [Rule([PermissionAction.Read], tags: [value])])),
            "role" => () => Compile(Role(value)),
            "include" => () => Compile([Role("Base"), Role("Agent", includes: [value])], ["Agent"], systemDeny: []),
            "action" => () => AuthorizationDefinition.Create([], [], [new PermissionAction(value)], SlashPaths, new Models.Home()),
            "known tag" => () => AuthorizationDefinition.Create([], [], [], SlashPaths, new Models.Home(), knownTags: [value]),
            _ => throw new ArgumentOutOfRangeException(nameof(place), place, null)
        };

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(create);
        Assert.Contains($"'{value}'", exception.Message);
        Assert.Contains("leading or trailing whitespace or an invisible character", exception.Message);
    }

    [Theory]
    [InlineData("ILight")]
    [InlineData("Light")]
    [InlineData("Outer+Nested")]
    public void WhenATypeIsNotAFullName_ThenTheRoleFailsToCompileNamingIt(string typeName)
    {
        // Arrange
        var role = Role("Reader", deny: [Rule([PermissionAction.Read], types: [typeName])]);

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => Compile(role));
        Assert.Equal(
            $"A rule of role 'Reader' has the type '{typeName}', which is not a full type name; name the type with its namespace, such as 'MyApp.Devices.ILight'.",
            exception.Message);
    }

    [Theory]
    [InlineData("include", "Role 'Agent {1}' includes ' Base', which has leading or trailing whitespace or an invisible character.")]
    [InlineData("path", "A rule of role 'Agent {1}' has the path ' Base' with leading or trailing whitespace or an invisible character.")]
    public void WhenTheOwnerOfAnInvalidNameHasBracesInItsName_ThenTheMessageNamesItAsWritten(string place, string expectedMessage)
    {
        // Arrange
        var owner = place == "include"
            ? Role("Agent {1}", includes: [" Base"])
            : Role("Agent {1}", deny: [Rule([PermissionAction.Read], paths: [" Base"])]);

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => Compile([Role("Base"), owner], ["Agent {1}"], systemDeny: []));
        Assert.Equal(expectedMessage, exception.Message);
    }

    [Theory]
    [InlineData("path", "**/Pass*")]
    [InlineData("path", "**/*word")]
    [InlineData("type", "Namotion.Interceptor.Authorization.Tests.Models.*")]
    [InlineData("type", "Namotion.Interceptor.Authorization.Tests.Models.Light")]
    [InlineData("type", "Namotion.Interceptor.Authorization.Tests.Outer+Nested")]
    [InlineData("type", "Namotion.Interceptor.Authorization.Tests.Generic`1")]
    [InlineData("tag", "secret-data")]
    [InlineData("tag", "area:kitchen")]
    [InlineData("tag", "gr\u00FC\u00DFe")]
    [InlineData("path", "**/Pa\u00DFwort")]
    [InlineData("path", "Rooms[Kitchen]/**")]
    [InlineData("path", "Rooms['it''s']/*")]
    [InlineData("path", "Rooms['']/**")]
    [InlineData("path", "Zimmer[K\u00FCche]/Sensor")]
    public void WhenASelectorIsLegitimate_ThenCompileSucceeds(string kind, string value)
    {
        // Arrange
        var rule = kind switch
        {
            "type" => Rule([PermissionAction.Read], types: [value]),
            "tag" => Rule([PermissionAction.Read], tags: [value]),
            _ => Rule([PermissionAction.Read], paths: [value])
        };
        var role = Role("Reader", deny: [rule]);

        // Act
        var policy = Compile(role);

        // Assert
        Assert.Single(policy.Roles);
    }
}
