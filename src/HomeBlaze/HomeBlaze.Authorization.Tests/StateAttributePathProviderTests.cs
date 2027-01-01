using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Paths;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class StateAttributePathProviderTests
{
    [Fact]
    public void WhenPathSeparator_ThenIsSlash()
    {
        var provider = new StateAttributePathProvider();
        Assert.Equal('/', provider.PathSeparator);
    }

    [Fact]
    public void WhenResolvingStateProperty_ThenResolvesCorrectly()
    {
        // Arrange
        var thing = new PathTestSubject(TestContext.Create()) { Name = "Test", Temperature = 21.5m };
        var registered = thing.TryGetRegisteredSubject()!;
        var provider = new StateAttributePathProvider();

        // Act
        var result = provider.TryGetPropertyFromPath(registered, "Temperature");

        // Assert
        Assert.NotNull(result);
        Assert.Equal("Temperature", result.Value.Property.Name);
    }

    [Fact]
    public void WhenResolvingNestedSubjectProperty_ThenNavigatesThroughChildProperty()
    {
        // Arrange
        var context = TestContext.Create();
        var thing = new PathTestSubject(context) { Name = "Root", Temperature = 21.5m };
        thing.Child = new PathTestSubject(context) { Name = "Device" };
        var registered = thing.TryGetRegisteredSubject()!;
        var provider = new StateAttributePathProvider();

        // Act
        var result = provider.TryGetPropertyFromPath(registered, "Child/Name");

        // Assert
        Assert.NotNull(result);
        Assert.Equal("Name", result.Value.Property.Name);
        Assert.Equal("Device", result.Value.Property.GetValue());
    }

    [Fact]
    public void WhenResolvingInlinePaths_ThenDictionaryKeyBecomesSegment()
    {
        // Arrange
        var context = TestContext.Create();
        var child = new PathTestSubject(context) { Name = "MyServer" };
        var root = new TestRoot(context);
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Servers"] = child };
        var registered = root.TryGetRegisteredSubject()!;
        var provider = new StateAttributePathProvider();

        // Act
        var result = provider.TryGetPropertyFromPath(registered, "Servers/Name");

        // Assert
        Assert.NotNull(result);
        Assert.Equal("Name", result.Value.Property.Name);
        Assert.Equal("MyServer", result.Value.Property.GetValue());
    }

    [Fact]
    public void WhenResolvingInlinePaths_ThenSubjectResolves()
    {
        // Arrange
        var context = TestContext.Create();
        var child = new PathTestSubject(context) { Name = "Device" };
        var root = new TestRoot(context);
        root.Children = new Dictionary<string, IInterceptorSubject> { ["MyDevice"] = child };
        var registered = root.TryGetRegisteredSubject()!;
        var provider = new StateAttributePathProvider();

        // Act
        var resolved = provider.TryGetSubjectFromPath(registered, "MyDevice");

        // Assert
        Assert.NotNull(resolved);
        Assert.Same(child, resolved.Subject);
    }

    [Fact]
    public void WhenBuildingPath_ThenUsesSlashSeparator()
    {
        // Arrange
        var context = TestContext.Create();
        var thing = new PathTestSubject(context) { Name = "Root", Temperature = 21.5m };
        thing.Child = new PathTestSubject(context) { Name = "Device" };
        var nameProperty = thing.Child.TryGetRegisteredSubject()!.TryGetProperty(nameof(PathTestSubject.Name))!;
        var provider = new StateAttributePathProvider();

        // Act
        var path = nameProperty.TryGetPath(provider, thing);

        // Assert
        Assert.Equal("Child/Name", path);
    }

    [Fact]
    public void WhenBuildingInlinePathsPath_ThenEmitsKeyAsPlainSegment()
    {
        // Arrange
        var context = TestContext.Create();
        var child = new PathTestSubject(context) { Name = "Server" };
        var root = new TestRoot(context)
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Servers"] = child }
        };
        var nameProperty = child.TryGetRegisteredSubject()!.TryGetProperty(nameof(PathTestSubject.Name))!;
        var provider = new StateAttributePathProvider();

        // Act
        var path = nameProperty.TryGetPath(provider, root);

        // Assert
        Assert.Equal("Servers/Name", path);
    }

    [Fact]
    public void WhenPropertyHasNoStateAttribute_ThenNotIncludedInProperties()
    {
        // Arrange
        var thing = new PathTestSubject(TestContext.Create()) { Name = "Test", Temperature = 21.5m };
        var registered = thing.TryGetRegisteredSubject()!;
        var provider = new StateAttributePathProvider();

        // Act
        var includedProperties = registered.Properties
            .Where(provider.IsPropertyIncluded)
            .Select(property => property.Name)
            .ToList();

        // Assert
        Assert.Contains(nameof(PathTestSubject.Name), includedProperties);
        Assert.Contains(nameof(PathTestSubject.Temperature), includedProperties);
        Assert.Contains(nameof(PathTestSubject.Child), includedProperties);
        Assert.DoesNotContain(nameof(PathTestSubject.Plain), includedProperties);
    }

    [Fact]
    public void WhenAStateDoesNotPublishItsChanges_ThenItIsNotIncluded()
    {
        // Arrange
        var subject = new PartlyPublishedThing(TestContext.Create()).TryGetRegisteredSubject()!;
        var provider = new StateAttributePathProvider();

        // Act
        var includedProperties = subject.Properties.Where(provider.IsPropertyIncluded).Select(property => property.Name).ToList();

        // Assert
        Assert.Contains(nameof(PartlyPublishedThing.Published), includedProperties);
        Assert.DoesNotContain(nameof(PartlyPublishedThing.Unpublished), includedProperties);
    }
}
