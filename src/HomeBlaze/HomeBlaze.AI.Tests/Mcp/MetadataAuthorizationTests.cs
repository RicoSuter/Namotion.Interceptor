using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
using HomeBlaze.Services.Lifecycle;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Xunit;

namespace HomeBlaze.AI.Tests.Mcp;

/// <summary>
/// The decision about metadata that does not exist yet, with the tag and path provider that rules are matched with.
/// </summary>
public class MetadataAuthorizationTests
{
    private const string PropertyName = nameof(TestThing.Temperature);

    private const string PropertyMetadataName = PropertyName + "@" + KnownAttributes.Metadata;

    // A rule, and whether it matches the metadata of the subject and that of the property.
    public static TheoryData<string, string, bool, bool> Rules => new()
    {
        { "tags", MemberTags.Metadata, true, true },
        { "tags", MemberTags.Attribute, false, true },
        { "tags", MemberTags.State, false, false },
        { "tags", MemberTags.Subjects, false, false },
        { "tags", MemberTags.Configuration, false, false },
        { "types", nameof(TestThing), true, true },
        { "types", nameof(TestFolder), false, false },
        { "paths", "Thing/" + KnownAttributes.Metadata, true, false },
        { "paths", "Thing/" + PropertyMetadataName, false, true },
        { "paths", "Thing/" + PropertyName, false, false },
        { "paths", "Thing/*", true, true },
        { "paths", "Other/**", false, false },
        { "paths", "**/" + KnownAttributes.Metadata, true, false },
        { "paths", "**/" + PropertyMetadataName, false, true },
        { "paths", "**/*" + KnownAttributes.Metadata, true, true },
        { "paths", "**/" + PropertyName, false, false }
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public void WhenMetadataDoesNotExistYet_ThenItIsDecidedAsOnceItExists(
        string selector, string value, bool matchesSubject, bool matchesProperty)
    {
        // Arrange
        var rule = CreateRule(selector, value);
        var (subject, root) = CreateThing();
        var allow = TestAccessPolicies.Create("allow", root, new AuthorizationRole { Name = "allow", Allow = [rule] }).Policy;
        var deny = TestAccessPolicies.Create("deny", root, new AuthorizationRole { Name = "deny", Includes = [BuiltInRoles.OperatorName], Deny = [rule] }).Policy;
        var propertiesBefore = subject.Properties;

        // Act
        var decisionsBefore = Decide(subject, allow, deny);
        var propertiesAfter = subject.Properties;
        AddMetadata(subject);
        var decisionsAfter = Decide(subject, allow, deny);

        // Assert
        Assert.Equal((matchesSubject, !matchesSubject, matchesProperty, !matchesProperty), decisionsBefore);
        Assert.Equal(decisionsBefore, decisionsAfter);
        Assert.Equal(propertiesBefore.AsEnumerable(), propertiesAfter.AsEnumerable());
        Assert.Equal(
            (allow.CanWrite(GetMember(subject, null)), deny.CanWrite(GetMember(subject, null)), allow.CanWrite(GetMember(subject, PropertyName)), deny.CanWrite(GetMember(subject, PropertyName))),
            decisionsAfter);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(PropertyName)]
    public void WhenMetadataExists_ThenTheProvidersGiveItTheDescribedTagsAndSegment(string? propertyName)
    {
        // Arrange
        var (subject, root) = CreateThing();
        AddMetadata(subject);
        var member = GetMember(subject, propertyName);
        using var service = new AuthorizationService(((IInterceptorSubject)root).Context, () => root);

        // Act
        var tags = new HomeBlazeMemberTagProvider().GetTags(member);
        var isNamed = service.PathProvider.TryGetPropertySegment(member, out var segment);

        // Assert
        Assert.Equal(propertyName is null ? [MemberTags.Metadata] : [MemberTags.Attribute, MemberTags.Metadata], tags.AsEnumerable());
        Assert.True(isNamed);
        Assert.Equal(MetadataValues.GetMemberName(propertyName), segment);
    }

    [Theory]
    [InlineData("Missing")]
    [InlineData(KnownAttributes.Metadata)]
    [InlineData(PropertyMetadataName)]
    public void WhenThePropertyCannotHaveMetadata_ThenItCannotBeWritten(string propertyName)
    {
        // Arrange
        var (subject, root) = CreateThing();
        AddMetadata(subject);
        var accessPolicy = TestAccessPolicies.Everything(root);

        // Act
        var canWrite = accessPolicy.CanWriteMetadata(subject, propertyName);

        // Assert
        Assert.False(canWrite);
        Assert.True(accessPolicy.CanWriteMetadata(subject, PropertyName));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(PropertyName)]
    public void WhenTheRegistrationIsStale_ThenItsMetadataCannotBeWritten(string? propertyName)
    {
        // Arrange
        var thing = new TestThing();
        var root = new AgentTestRoot(CreateContext()) { Children = new Dictionary<string, IInterceptorSubject> { ["Thing"] = thing } };
        var stale = thing.TryGetRegisteredSubject()!;
        root.Children = new Dictionary<string, IInterceptorSubject>();
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Thing"] = thing };
        var accessPolicy = TestAccessPolicies.Everything(root);

        // Act
        var canWriteStale = accessPolicy.CanWriteMetadata(stale, propertyName);
        var canWriteCurrent = accessPolicy.CanWriteMetadata(thing.TryGetRegisteredSubject()!, propertyName);

        // Assert
        Assert.False(canWriteStale);
        Assert.True(canWriteCurrent);
    }

    [Fact]
    public void WhenTheMetadataOfASubjectDoesNotExistYet_ThenTheCheckAllocatesNothing()
    {
        // Arrange
        var (subject, root) = CreateThing();
        var policy = TestAccessPolicies.Create("writer", root, new AuthorizationRole
        {
            Name = "writer",
            Allow = [new PermissionRule { Tags = [MemberTags.Metadata], Actions = [PermissionAction.Write] }],
            Deny = [new PermissionRule { Paths = ["**/Other"], Actions = [PermissionAction.Write] }]
        }).Policy;
        var canWrite = policy.CanWriteMetadata(subject, null);

        // Act
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            canWrite &= policy.CanWriteMetadata(subject, null);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.True(canWrite);
        Assert.Equal(0, allocated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheAccessPolicyDoesNotDecideAboutMetadata_ThenItCannotBeWritten(bool hasMetadata)
    {
        // Arrange
        var (subject, _) = CreateThing();
        if (hasMetadata)
        {
            AddMetadata(subject);
        }

        var configuration = new McpServerConfiguration { PathProvider = new StateAttributePathProvider(), AccessPolicy = new MembersOnlyAccessPolicy() };
        var unrestricted = new McpServerConfiguration { PathProvider = new StateAttributePathProvider() };

        // Act
        var canWrite = AgentMetadataAccess.CanWriteMetadata(subject, null, configuration);
        var canWriteProperty = AgentMetadataAccess.CanWriteMetadata(subject, PropertyName, configuration);
        var canWriteUnrestricted = AgentMetadataAccess.CanWriteMetadata(subject, null, unrestricted);

        // Assert
        Assert.False(canWrite);
        Assert.False(canWriteProperty);
        Assert.True(canWriteUnrestricted);
    }

    private static (bool AllowSubject, bool DenySubject, bool AllowProperty, bool DenyProperty) Decide(
        RegisteredSubject subject, AuthorizationPolicy allow, AuthorizationPolicy deny) =>
        (allow.CanWriteMetadata(subject, null),
            deny.CanWriteMetadata(subject, null),
            allow.CanWriteMetadata(subject, PropertyName),
            deny.CanWriteMetadata(subject, PropertyName));

    private static PermissionRule CreateRule(string selector, string value)
    {
        var rule = new PermissionRule { Actions = [PermissionAction.Write] };
        return selector switch
        {
            "tags" => rule with { Tags = [value] },
            "types" => rule with { Types = [value] },
            _ => rule with { Paths = [value] }
        };
    }

    private static void AddMetadata(RegisteredSubject subject)
    {
        MetadataValues.Set(subject, null, ImmutableDictionary<string, JsonElement>.Empty);
        MetadataValues.Set(subject, PropertyName, ImmutableDictionary<string, JsonElement>.Empty);
    }

    private static RegisteredSubjectProperty GetMember(RegisteredSubject subject, string? propertyName) =>
        subject.TryGetProperty(MetadataValues.GetMemberName(propertyName))!;

    private static (RegisteredSubject Thing, AgentTestRoot Root) CreateThing()
    {
        var thing = new TestThing { Name = "Pump" };
        var root = new AgentTestRoot(CreateContext()) { Children = new Dictionary<string, IInterceptorSubject> { ["Thing"] = thing } };
        return (thing.TryGetRegisteredSubject()!, root);
    }

    private static IInterceptorSubjectContext CreateContext() =>
        InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);

    private sealed class MembersOnlyAccessPolicy : IMcpAccessPolicy
    {
        public bool IsAllowed(RegisteredSubjectProperty member, string action) => true;
    }
}
