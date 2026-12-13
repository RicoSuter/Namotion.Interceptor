using System.Collections.Immutable;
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

    private const string NotAFullName = "which is not a full type name; name the type with its namespace, such as 'MyApp.Devices.ILight'.";
    private const string AGenericType = "which names a generic type; generic types cannot be selected by type, use paths or tags.";
    private const string AssemblyQualified = "which is assembly-qualified; name the type without its assembly, such as 'MyApp.Devices.ILight'.";
    private const string AWildcard = "which is a wildcard; types take no wildcards, use paths or tags.";
    private const string NotATypeName = "which is not a type name, such as 'MyApp.Devices.ILight'.";

    [Theory]
    [InlineData("ILight", NotAFullName)]
    [InlineData("Light", NotAFullName)]
    [InlineData("Outer+Nested", NotAFullName)]
    [InlineData("MyApp.Box`1", AGenericType)]
    [InlineData("MyApp.IBox<int>", AGenericType)]
    [InlineData("MyApp.Box`1[[System.Int32, System.Private.CoreLib]]", AGenericType)]
    [InlineData("MyApp.ILight[]", AGenericType)]
    [InlineData("MyApp.ILight, MyApp", AssemblyQualified)]
    [InlineData("Namotion.Interceptor.Authorization.Tests.Models.*", AWildcard)]
    [InlineData("MyApp.Devices.?", AWildcard)]
    [InlineData("MyApp. ILight", NotATypeName)]
    [InlineData("MyApp..ILight", NotATypeName)]
    [InlineData("MyApp.ILight.", NotATypeName)]
    [InlineData("MyApp.Outer+", NotATypeName)]
    [InlineData("MyApp.ILight&", NotATypeName)]
    [InlineData("MyApp.Outer+Inner.Leaf", NotATypeName)]
    [InlineData("MyApp.1Light", NotATypeName)]
    [InlineData("MyApp.\u0301Light", NotATypeName)]
    [InlineData("MyApp.Li\uD800ght", NotATypeName)]
    public void WhenATypeCanNeverMatchASubjectType_ThenTheRoleFailsToCompileNamingIt(string typeName, string reason)
    {
        // Arrange
        var role = Role("Reader", deny: [Rule([PermissionAction.Read], types: [typeName])]);

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(() => Compile(role));
        Assert.Equal($"A rule of role 'Reader' has the type '{typeName}', {reason}", exception.Message);
    }

    [Fact]
    public void WhenASystemRuleNamesATypeWithoutItsNamespace_ThenTheDefinitionFailsToCreate()
    {
        // Arrange
        ImmutableArray<PermissionRule> systemDeny = [Rule([PermissionAction.Read], types: [nameof(Models.Wifi)])];

        // Act & Assert
        var exception = Assert.Throws<AuthorizationException>(
            () => AuthorizationDefinition.Create([], systemDeny, KnownActions, SlashPaths, new Models.Home(), TestTags.Default));
        Assert.Equal($"A rule of the system rules has the type 'Wifi', {NotAFullName}", exception.Message);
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
    [InlineData("type", "Namotion.Interceptor.Authorization.Tests.Models.Light")]
    [InlineData("type", "Namotion.Interceptor.Authorization.Tests.Outer+Nested")]
    [InlineData("type", "MyApp._Private2.Light_1")]
    [InlineData("type", "Combining.Cafe\u0301")]
    [InlineData("type", "Combining.\u216B")]
    [InlineData("type", "Combining.\U0001D400x")]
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
