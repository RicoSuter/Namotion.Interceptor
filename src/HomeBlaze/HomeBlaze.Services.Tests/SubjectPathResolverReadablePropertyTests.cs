using HomeBlaze.Abstractions;
using HomeBlaze.Services.Tests.Attributes;
using HomeBlaze.Services.Tests.Models;

namespace HomeBlaze.Services.Tests;

public class SubjectPathResolverReadablePropertyTests : SubjectPathResolverTestBase
{
    [Fact]
    public void WhenPathIsAPropertyName_ThenThePropertyOfTheSubjectIsResolved()
    {
        // Arrange
        var subject = new TestContainer(Context) { Name = "Subject" };

        // Act
        var property = Resolver.ResolveReadableProperty(nameof(TestContainer.Name), PathStyle.Canonical, subject);

        // Assert
        Assert.NotNull(property);
        Assert.Same(subject, property.Subject);
        Assert.Equal(nameof(TestContainer.Name), property.Name);
    }

    [Fact]
    public void WhenPathLeadsThroughAMember_ThenThePropertyOfTheMemberIsResolved()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Child" };
        var subject = new TestContainer(Context) { Name = "Subject", Child = child };

        // Act
        var property = Resolver.ResolveReadableProperty("Child/Name", PathStyle.Canonical, subject);

        // Assert
        Assert.NotNull(property);
        Assert.Same(child, property.Subject);
        Assert.Equal("Child", property.GetValue());
    }

    [Fact]
    public void WhenAPropertyIsNotReadable_ThenNullIsResolved()
    {
        // Arrange
        var subject = new SecretConfigTestSubject(Context) { SecretKey = "s3cr3t" };

        // Act
        var plain = Resolver.ResolveReadableProperty(nameof(SecretConfigTestSubject.PlainText), PathStyle.Canonical, subject);
        var excluded = Resolver.ResolveReadableProperty(nameof(SecretConfigTestSubject.RawSource), PathStyle.Canonical, subject);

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
        var property = Resolver.ResolveReadableProperty(path, PathStyle.Canonical, subject);

        // Assert
        Assert.Null(property);
    }

    [Fact]
    public void WhenPathLeadsNowhere_ThenNullIsResolved()
    {
        // Arrange
        var subject = new TestContainer(Context) { Name = "Subject" };

        // Act
        var property = Resolver.ResolveReadableProperty("Nothing/Name", PathStyle.Canonical, subject);

        // Assert
        Assert.Null(property);
    }
}
