using System.Runtime.InteropServices;
using HomeBlaze.Abstractions;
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

    [Fact]
    public void WhenASecretConfigurationPropertyHasNoConfigurationAttributeYet_ThenItIsTaggedConfigurationAndSecret()
    {
        // Arrange
        // A registry context without the HomeBlaze markers: the attribute initializer has not run yet.
        var context = InterceptorSubjectContext.Create().WithRegistry();
        var member = new TagTestSubject(context).TryGetRegisteredSubject()!.TryGetProperty(nameof(TagTestSubject.Password))!;

        // Act
        var tags = _provider.GetTags(member);

        // Assert
        Assert.Null(member.TryGetAttribute(KnownAttributes.Configuration));
        AssertTags([MemberTags.Configuration, MemberTags.Secret], tags);
    }

    [Fact]
    public void WhenAConfigurationPropertyHasNoConfigurationAttributeYet_ThenItIsTaggedConfiguration()
    {
        // Arrange
        // A registry context without the HomeBlaze markers: the attribute initializer has not run yet.
        var context = InterceptorSubjectContext.Create().WithRegistry();
        var member = new TagTestSubject(context).TryGetRegisteredSubject()!.TryGetProperty(nameof(TagTestSubject.Host))!;

        // Act
        var tags = _provider.GetTags(member);

        // Assert
        Assert.Null(member.TryGetAttribute(KnownAttributes.Configuration));
        AssertTags([MemberTags.Configuration], tags);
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

    private static RegisteredSubjectProperty GetMember(string name) =>
        CreateSubject().TryGetProperty(name) ?? throw new InvalidOperationException($"Member '{name}' is not registered.");

    private static RegisteredSubject CreateSubject() =>
        new TagTestSubject(TestContext.Create()).TryGetRegisteredSubject()!;

    private static void AssertTags(string[] expected, IReadOnlyCollection<string> actual) =>
        Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
}
