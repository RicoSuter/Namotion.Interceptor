using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services.Tests.Models;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Services.Tests;

/// <summary>
/// Tests for the ResolveScopedValue extension method with a subject that is on no page.
/// </summary>
public class SubjectPathResolverResolveScopedValueTests : SubjectPathResolverTestBase
{
    [Fact]
    public void WhenAPathGoesUpToTheParent_ThenTheValueOfItsPropertyIsResolved()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "ChildName" };
        var root = new TestContainer(Context) { Name = "RootName", Child = child };
        RootManager.Root = root;

        // Act - "../Name" from child resolves root's Name
        var result = Resolver.ResolveScopedValue("../Name", PathStyle.Canonical, child, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("RootName", result);
    }

    [Fact]
    public void WhenARelativePathLeadsThroughInlinePaths_ThenTheValueIsResolved()
    {
        // Arrange
        var motor = new TestContainerWithChildren(Context) { Name = "Motor1" };
        var root = new TestContainerWithChildren(Context) { Name = "Root" };
        root.Children["motor"] = motor;
        RootManager.Root = root;

        // Act - "motor/Name" relative to root resolves via InlinePaths
        var result = Resolver.ResolveScopedValue("motor/Name", PathStyle.Canonical, root, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("Motor1", result);
    }

    [Fact]
    public void WhenAPathEndsAtAnAttribute_ThenItResolvesTheValueOfTheAttribute()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Motor" };
        var root = new TestContainer(Context) { Name = "Root", Child = child };
        RootManager.Root = root;
        var attribute = child.TryGetRegisteredProperty(nameof(TestContainer.Name))!
            .AddAttribute("Unit", typeof(string), _ => "rpm", null);

        // Act
        var value = Resolver.ResolveScopedValue($"/Child/{attribute.Name}", PathStyle.Canonical, root, FixedPermissions.Unrestricted);
        var property = Resolver.ResolveScopedProperty($"/Child/{attribute.Name}", PathStyle.Canonical, root, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("Name@Unit", attribute.Name);
        Assert.Equal("rpm", value);
        Assert.Same(attribute, property);
    }

    [Fact]
    public void WhenTheViewerMayNotReadTheProperty_ThenNoValueIsResolved()
    {
        // Arrange
        var child = new TestContainer(Context) { Name = "Motor" };
        var root = new TestContainer(Context) { Name = "Root", Child = child };
        RootManager.Root = root;
        var permissions = new TestUserPermissions { CannotRead = { child.TryGetRegisteredProperty(nameof(TestContainer.Name))! } };

        // Act
        var value = Resolver.ResolveScopedValue("/Child/Name", PathStyle.Canonical, root, permissions);
        var deniedValue = Resolver.ResolveScopedValue("/Child/Name", PathStyle.Canonical, root, FixedPermissions.DenyAll);
        var unrestrictedValue = Resolver.ResolveScopedValue("/Child/Name", PathStyle.Canonical, root, FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(value);
        Assert.Null(deniedValue);
        Assert.Equal("Motor", unrestrictedValue);
    }
}
