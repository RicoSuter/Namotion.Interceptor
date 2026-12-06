using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Tests.Attributes;
using HomeBlaze.Services.Tests.Models;

namespace HomeBlaze.Services.Tests;

public class SubjectPathResolverExtensionsResolveReadablePropertyFromTests : SubjectPathResolverTestBase
{
    [Fact]
    public void WhenPathIsAPropertyName_ThenThePropertyOfTheSubjectIsResolved()
    {
        // Arrange
        var subject = new TestContainer(Context) { Name = "Subject" };

        // Act
        var property = Resolver.ResolveReadablePropertyFrom(nameof(TestContainer.Name), subject, FixedPermissions.Unrestricted);

        // Assert
        Assert.NotNull(property);
        Assert.Same(subject, property.Subject);
        Assert.Equal(nameof(TestContainer.Name), property.Name);
    }

    [Theory]
    [InlineData("Child/Name")]
    [InlineData("./Child/Name")]
    public void WhenPathLeadsThroughAMember_ThenThePropertyOfTheMemberIsResolved(string path)
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Child" };
        var subject = new TestContainer(Context) { Name = "Subject", Child = child };

        // Act
        var property = Resolver.ResolveReadablePropertyFrom(path, subject, FixedPermissions.Unrestricted);

        // Assert
        Assert.NotNull(property);
        Assert.Same(child, property.Subject);
        Assert.Equal("Child", property.GetValue());
    }

    [Fact]
    public void WhenPropertyIsNotDisplayable_ThenNullIsResolved()
    {
        // Arrange
        var subject = new SecretConfigTestSubject(Context) { SecretKey = "s3cr3t" };

        // Act
        var plain = Resolver.ResolveReadablePropertyFrom(nameof(SecretConfigTestSubject.PlainText), subject, FixedPermissions.Unrestricted);
        var excluded = Resolver.ResolveReadablePropertyFrom(nameof(SecretConfigTestSubject.RawSource), subject, FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(plain);
        Assert.Null(excluded);
    }

    [Theory]
    [InlineData("Child/")]
    [InlineData("")]
    [InlineData("/")]
    public void WhenPathHasNoPropertyName_ThenNullIsResolved(string path)
    {
        // Arrange
        var subject = new TestContainer(Context) { Name = "Subject", Child = new TestContainer(Context) { Name = "Child" } };

        // Act
        var property = Resolver.ResolveReadablePropertyFrom(path, subject, FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(property);
    }

    [Fact]
    public void WhenPathLeadsNowhere_ThenNullIsResolved()
    {
        // Arrange
        var subject = new TestContainer(Context) { Name = "Subject" };

        // Act
        var property = Resolver.ResolveReadablePropertyFrom("Nothing/Name", subject, FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(property);
    }
}
