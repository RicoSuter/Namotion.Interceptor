using System.Runtime.InteropServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Services.Diagnostics;
using HomeBlaze.Services.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class HomeBlazeMemberTagProviderTests
{
    private readonly HomeBlazeMemberTagProvider _provider = new();

    [Theory]
    [InlineData(nameof(TagTestSubject.Temperature), MemberTags.State)]
    [InlineData(nameof(TagTestSubject.Host), MemberTags.Configuration)]
    [InlineData(nameof(TagTestSubject.Password), MemberTags.Configuration, MemberTags.Secret)]
    [InlineData("GetCount", MemberTags.Query)]
    [InlineData("GetEntries", MemberTags.Query, MemberTags.Unfiltered)]
    [InlineData("Start", MemberTags.Operation)]
    [InlineData("Reset", MemberTags.Operation, MemberTags.RequiresConfirmation)]
    [InlineData("Configure", MemberTags.Operation, MemberTags.Administration)]
    [InlineData("Rewrite", MemberTags.Operation)]
    [InlineData("Pair", MemberTags.Operation, MemberTags.RequiresUserInterface)]
    [InlineData(nameof(TagTestSubject.Child), MemberTags.Subjects)]
    public void WhenAMemberHasMarkers_ThenItIsTaggedWithTheirTags(string memberName, params string[] expectedTags)
    {
        // Arrange
        var member = GetMember(memberName);

        // Act
        var tags = _provider.GetTags(member);

        // Assert
        AssertTags(expectedTags, tags);
    }

    [Theory]
    [InlineData(nameof(TagTestSubject.Host), MemberTags.Configuration)]
    [InlineData(nameof(TagTestSubject.Password), MemberTags.Configuration, MemberTags.Secret)]
    public void WhenAConfigurationPropertyHasNoConfigurationAttributeYet_ThenItIsTaggedFromTheType(string memberName, params string[] expectedTags)
    {
        // Arrange
        // A registry context without the HomeBlaze markers: the attribute initializer has not run yet.
        var context = InterceptorSubjectContext.Create().WithRegistry();
        var member = new TagTestSubject(context).TryGetRegisteredSubject()!.TryGetProperty(memberName)!;

        // Act
        var tags = _provider.GetTags(member);

        // Assert
        Assert.Null(member.TryGetAttribute(KnownAttributes.Configuration));
        AssertTags(expectedTags, tags);
    }

    [Fact]
    public void WhenGetRecentLogsIsTagged_ThenItCarriesQueryAndUnfiltered()
    {
        // Arrange
        var hostSystem = new HostSystem(NullLogger<HostSystem>.Instance);
        ((IInterceptorSubject)hostSystem).Context.AddFallbackContext(TestContext.Create());
        var logs = hostSystem.Logs.TryGetRegisteredSubject()!.TryGetProperty(nameof(HostLogs.GetRecentLogs))!;
        var events = hostSystem.Events.TryGetRegisteredSubject()!.TryGetProperty(nameof(HostEvents.GetRecentEvents))!;

        // Act
        var logsTags = _provider.GetTags(logs);
        var eventsTags = _provider.GetTags(events);

        // Assert
        AssertTags([MemberTags.Query, MemberTags.Unfiltered], logsTags);
        AssertTags([MemberTags.Query, MemberTags.Unfiltered], eventsTags);
    }

    [Fact]
    public void WhenASubclassOverridesGetRecentLogsWithoutTheMarker_ThenItIsStillUnfiltered()
    {
        // Arrange
        var subject = new UnfilteredLogsOverrideTestSubject(TestContext.Create()).TryGetRegisteredSubject()!;
        var member = subject.TryGetProperty("GetRecentLogs")!;

        // Act
        var tags = _provider.GetTags(member);

        // Assert
        AssertTags([MemberTags.Query, MemberTags.Unfiltered], tags);
    }

    [Fact]
    public void WhenAMemberIsAnAttribute_ThenItIsTaggedAttribute()
    {
        // Arrange
        var member = GetMember(nameof(TagTestSubject.Temperature)).TryGetAttribute(KnownAttributes.Minimum)!;

        // Act
        var tags = _provider.GetTags(member);

        // Assert
        AssertTags([MemberTags.Attribute], tags);
    }

    [Fact]
    public void WhenAMemberIsTheMetadataOfASubject_ThenItIsTaggedMetadata()
    {
        // Arrange
        var subject = CreateSubject();
        var member = TestMetadata.AddSubjectMetadata(subject);

        // Act
        var tags = _provider.GetTags(member);

        // Assert
        AssertTags([MemberTags.Metadata], tags);
    }

    [Fact]
    public void WhenAMemberIsTheMetadataOfAProperty_ThenItIsTaggedMetadataAndAttribute()
    {
        // Arrange
        var subject = CreateSubject();
        var member = TestMetadata.AddPropertyMetadata(subject, nameof(TagTestSubject.Temperature));

        // Act
        var tags = _provider.GetTags(member);

        // Assert
        AssertTags([MemberTags.Attribute, MemberTags.Metadata], tags);
    }

    [Fact]
    public void WhenAPropertyHasNoMarker_ThenItHasNoTagsAndTheArrayIsNotDefault()
    {
        // Arrange
        var member = GetMember(nameof(TagTestSubject.Plain));

        // Act
        var tags = _provider.GetTags(member);

        // Assert
        Assert.False(tags.IsDefault);
        Assert.Empty(tags);
    }

    [Fact]
    public void WhenTwoMembersHaveTheSameTags_ThenTheSameCachedArrayIsReturned()
    {
        // Arrange
        var first = CreateSubject().TryGetProperty(nameof(TagTestSubject.Password))!;
        var second = CreateSubject().TryGetProperty(nameof(TagTestSubject.Password))!;

        // Act
        var firstTags = _provider.GetTags(first);
        var secondTags = _provider.GetTags(second);

        // Assert
        Assert.Same(ImmutableCollectionsMarshal.AsArray(firstTags), ImmutableCollectionsMarshal.AsArray(secondTags));
    }

    [Fact]
    public void WhenAPropertyOfAnInterfaceTypeHasAThrowingGetter_ThenItsTagsAreReturnedWithoutReadingIt()
    {
        // Arrange
        var subject = CreateSubject();
        var isRead = false;
        var reads = 0;
        // Registering the property reads it once.
        var member = subject.AddProperty("Items", typeof(IEnumerable<int>), _ =>
        {
            if (!isRead)
            {
                return null;
            }

            reads++;
            throw new InvalidOperationException("The getter must not be read.");
        }, null);
        isRead = true;

        // Act
        var tags = _provider.GetTags(member);

        // Assert
        Assert.Empty(tags);
        Assert.Equal(0, reads);
    }

    [Fact]
    public void WhenAMarkerIsAddedAfterTheFirstLookup_ThenItsTagIsReturned()
    {
        // Arrange
        var member = GetMember(nameof(TagTestSubject.Plain));
        var tagsBefore = _provider.GetTags(member);

        // Act
        member.AddAttribute(KnownAttributes.State, typeof(object), _ => null, null);
        var tagsAfter = _provider.GetTags(member);

        // Assert
        Assert.Empty(tagsBefore);
        AssertTags([MemberTags.State], tagsAfter);
    }

    [Fact]
    public void WhenTheTagsOfAMemberAreReadTwice_ThenTheSameArrayIsReturned()
    {
        // Arrange
        var member = GetMember(nameof(TagTestSubject.Temperature));

        // Act
        var first = _provider.GetTags(member);
        var second = _provider.GetTags(member);

        // Assert
        Assert.Same(ImmutableCollectionsMarshal.AsArray(first), ImmutableCollectionsMarshal.AsArray(second));
    }

    [Fact]
    public void WhenTheTagsAreDeclared_ThenSecretAccessControlAgentChatAndUnfilteredAreTheOptInTags()
    {
        // Act
        var optOutTags = _provider.OptOutTags;
        var optInTags = _provider.OptInTags;

        // Assert
        Assert.Equal<string>([MemberTags.Secret, MemberTags.AccessControl, MemberTags.AgentChat, MemberTags.Unfiltered], optInTags);
        Assert.DoesNotContain(MemberTags.Secret, optOutTags);
        Assert.DoesNotContain(MemberTags.AccessControl, optOutTags);
        Assert.DoesNotContain(MemberTags.AgentChat, optOutTags);
        Assert.DoesNotContain(MemberTags.Unfiltered, optOutTags);
        Assert.Equal<string>(MemberTags.All, [.. optOutTags, .. optInTags]);
    }

    [Fact]
    public void WhenAnyRegisteredMemberOfAuthorizationOrRoleIsTagged_ThenItCarriesAccessControl()
    {
        // Arrange
        var (authorization, role) = CreateAuthorization();
        var members = GetMembersWithMetadata(authorization).Concat(GetMembersWithMetadata(role)).ToList();

        // Act
        var tagsByMember = members.Select(member => (Member: member, Tags: _provider.GetTags(member))).ToList();

        // Assert
        Assert.Contains(members, member => member.Name == nameof(Authorization.Roles));
        Assert.Contains(members, member => member.Name == nameof(Role.Allow));
        Assert.Contains(members, member => member.IsAttribute);
        Assert.Contains(members, member => member.IsMetadata());
        Assert.All(tagsByMember, entry => Assert.True(
            entry.Tags.Contains(MemberTags.AccessControl),
            $"{entry.Member.Parent.Subject.GetType().Name}.{entry.Member.Name}"));
    }

    [Fact]
    public void WhenAMemberIsOfAnotherSubject_ThenItDoesNotCarryAccessControl()
    {
        // Arrange
        var subject = CreateSubject();
        TestMetadata.AddSubjectMetadata(subject);

        // Act
        var tags = subject.Properties.SelectMany(member => _provider.GetTags(member));

        // Assert
        Assert.DoesNotContain(MemberTags.AccessControl, tags);
    }

    [Fact]
    public void WhenAnyRegisteredMemberIsTagged_ThenItCarriesAtMostOneOptInTag()
    {
        // Arrange
        var context = TestContext.Create();
        var (authorization, role) = CreateAuthorization();
        var members = new[]
            {
                authorization,
                role,
                new TagTestSubject(context).TryGetRegisteredSubject()!,
                new TestAgent(context).TryGetRegisteredSubject()!,
                new TestPrincipal(context).TryGetRegisteredSubject()!,
                new User(context).TryGetRegisteredSubject()!
            }
            .SelectMany(GetMembersWithMetadata)
            .ToList();

        // Act
        var optInTagCounts = members.Select(member => _provider.GetTags(member).Count(tag => _provider.OptInTags.Contains(tag)));

        // Assert
        Assert.All(optInTagCounts, count => Assert.InRange(count, 0, 1));
        Assert.All(_provider.OptInTags, tag => Assert.Contains(members, member => _provider.GetTags(member).Contains(tag)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheMetadataOfAnAuthorizationOrRoleDoesNotExistYet_ThenItsTagsIncludeAccessControl(bool isAttribute)
    {
        // Arrange
        var (authorization, role) = CreateAuthorization();

        // Act
        var authorizationTags = HomeBlazeMemberTagProvider.GetMetadataTags(authorization, isAttribute);
        var roleTags = HomeBlazeMemberTagProvider.GetMetadataTags(role, isAttribute);

        // Assert
        Assert.Contains(MemberTags.AccessControl, authorizationTags);
        Assert.Contains(MemberTags.AccessControl, roleTags);
    }

    private static (RegisteredSubject Authorization, RegisteredSubject Role) CreateAuthorization()
    {
        var context = TestContext.Create();
        var role = new Role(context);
        var authorization = new Authorization(context) { Roles = new Dictionary<string, Role> { ["myrole"] = role } };
        return (authorization.TryGetRegisteredSubject()!, role.TryGetRegisteredSubject()!);
    }

    // Every registered member of the subject after it gets metadata for itself and for its first property.
    private static IEnumerable<RegisteredSubjectProperty> GetMembersWithMetadata(RegisteredSubject subject)
    {
        TestMetadata.AddPropertyMetadata(subject, subject.Properties[0].Name);
        TestMetadata.AddSubjectMetadata(subject);
        return subject.Properties;
    }

    private static RegisteredSubjectProperty GetMember(string name) =>
        CreateSubject().TryGetProperty(name) ?? throw new InvalidOperationException($"Member '{name}' is not registered.");

    private static RegisteredSubject CreateSubject() =>
        new TagTestSubject(TestContext.Create()).TryGetRegisteredSubject()!;

    private static void AssertTags(string[] expected, IReadOnlyCollection<string> actual) =>
        Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
}
