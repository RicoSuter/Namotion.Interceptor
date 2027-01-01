using System.Collections.Immutable;
using System.Linq;
using static Namotion.Interceptor.Authorization.Tests.Policies;

namespace Namotion.Interceptor.Authorization.Tests.Rules;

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
    [InlineData("opt-out tag", "state ")]
    [InlineData("opt-out tag", "st\u200Bate")]
    [InlineData("opt-in tag", "unfiltered ")]
    [InlineData("opt-in tag", "unfil\u200Btered")]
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
            "action" => () => AuthorizationDefinition.Create([], [], [new PermissionAction(value)], SlashPaths, new Models.Home(), TestTags.Default),
            "opt-out tag" => () => AuthorizationDefinition.Create([], [], [], SlashPaths, new Models.Home(), new DelegateTagProvider(_ => [], [value], [])),
            "opt-in tag" => () => AuthorizationDefinition.Create([], [], [], SlashPaths, new Models.Home(), new DelegateTagProvider(_ => [], [], [value])),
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
    [InlineData("MyApp.Box`1")]
    [InlineData("MyApp.IBox<int>")]
    [InlineData("MyApp.Box`1[[System.Int32, System.Private.CoreLib]]")]
    [InlineData("MyApp.ILight[]")]
    [InlineData("MyApp.ILight, MyApp")]
    [InlineData("Namotion.Interceptor.Authorization.Tests.Models.*")]
    [InlineData("MyApp.Devices.?")]
    [InlineData("MyApp. ILight")]
    [InlineData("MyApp..ILight")]
    [InlineData("MyApp.ILight.")]
    [InlineData("MyApp.Outer+")]
    [InlineData("MyApp.ILight&")]
    [InlineData("MyApp.Outer+Inner.Leaf")]
    [InlineData("MyApp.1Light")]
    [InlineData("MyApp.\u0301Light")]
    [InlineData("MyApp.Li\uD800ght")]
    [InlineData("MyApp.\U0001D400x")]
    public void WhenATypeCanNeverMatchASubjectType_ThenTheRoleFailsToCompileNamingIt(string typeName)
    {
        // Arrange
        var role = Role("Reader", deny: [Rule([PermissionAction.Read], types: [typeName])]);

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => Compile(role));
        Assert.StartsWith($"A rule of role 'Reader' has the type '{typeName}', which is not a full type name", exception.Message);
    }

    [Fact]
    public void WhenASystemRuleNamesATypeWithoutItsNamespace_ThenTheDefinitionFailsToCreate()
    {
        // Arrange
        ImmutableArray<PermissionRule> systemDeny = [Rule([PermissionAction.Read], types: [nameof(Models.Wifi)])];

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(
            () => AuthorizationDefinition.Create([], systemDeny, KnownActions, SlashPaths, new Models.Home(), TestTags.Default));
        Assert.StartsWith("A rule of the system rules has the type 'Wifi', which is not a full type name", exception.Message);
    }

    [Theory]
    [InlineData("path", "**/Pass*")]
    [InlineData("path", "**/*word")]
    [InlineData("type", "Namotion.Interceptor.Authorization.Tests.Models.Light")]
    [InlineData("type", "Namotion.Interceptor.Authorization.Tests.Outer+Nested")]
    [InlineData("type", "MyApp._Private2.Light_1")]
    [InlineData("type", "Combining.Cafe\u0301")]
    [InlineData("type", "Combining.\u216B")]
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
        var tags = kind == "tag" ? new DelegateTagProvider(_ => [], [value]) : null;

        // Act
        var exception = Record.Exception(() => Compile([role], [role.Name], systemDeny: [], tags));

        // Assert
        Assert.Null(exception);
    }
}
