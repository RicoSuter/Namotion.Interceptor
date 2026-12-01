using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Tests.Attributes;
using HomeBlaze.Services.Tests.Models;

namespace HomeBlaze.Services.Tests;

public class SubjectPathResolverExtensionsResolveShownPropertyFromTests : SubjectPathResolverTestBase
{
    [Fact]
    public void WhenPathIsAPropertyName_ThenThePropertyOfTheSubjectIsResolved()
    {
        // Arrange
        var subject = new TestContainer(Context) { Name = "Subject" };

        // Act
        var property = Resolver.ResolveShownPropertyFrom(nameof(TestContainer.Name), subject, UnrestrictedPermissions.Instance);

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
        var property = Resolver.ResolveShownPropertyFrom(path, subject, UnrestrictedPermissions.Instance);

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
        var plain = Resolver.ResolveShownPropertyFrom(nameof(SecretConfigTestSubject.PlainText), subject, UnrestrictedPermissions.Instance);
        var excluded = Resolver.ResolveShownPropertyFrom(nameof(SecretConfigTestSubject.RawSource), subject, UnrestrictedPermissions.Instance);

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
        var property = Resolver.ResolveShownPropertyFrom(path, subject, UnrestrictedPermissions.Instance);

        // Assert
        Assert.Null(property);
    }

    [Fact]
    public void WhenPathLeadsNowhere_ThenNullIsResolved()
    {
        // Arrange
        var subject = new TestContainer(Context) { Name = "Subject" };

        // Act
        var property = Resolver.ResolveShownPropertyFrom("Nothing/Name", subject, UnrestrictedPermissions.Instance);

        // Assert
        Assert.Null(property);
    }
}
