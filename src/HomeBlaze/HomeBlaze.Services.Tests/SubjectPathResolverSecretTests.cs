using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Lifecycle;
using HomeBlaze.Services.Tests.Attributes;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests;

public class SubjectPathResolverSecretTests
{
    [Fact]
    public void WhenResolvingASecretConfigurationPropertyForDisplay_ThenNothingIsResolved()
    {
        // Arrange
        var (resolver, root) = CreateResolver();

        // Act
        var property = resolver.ResolveScopedDisplayableProperty("/SecretKey", PathStyle.Canonical, root, FixedPermissions.Unrestricted);
        var value = resolver.ResolveScopedValue("/SecretKey", PathStyle.Canonical, root, FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(property);
        Assert.Null(value);
        Assert.NotNull(resolver.ResolveScopedProperty("/SecretKey", PathStyle.Canonical, root, FixedPermissions.Unrestricted));
    }

    [Fact]
    public void WhenResolvingANonSecretConfigurationPropertyForDisplay_ThenItsValueIsResolved()
    {
        // Arrange
        var (resolver, root) = CreateResolver();

        // Act
        var property = resolver.ResolveScopedDisplayableProperty("/PublicConfig", PathStyle.Canonical, root, FixedPermissions.Unrestricted);
        var value = resolver.ResolveScopedValue("PublicConfig", PathStyle.Canonical, root, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("PublicConfig", property?.Name);
        Assert.Equal("visible", value);
    }

    [Fact]
    public void WhenResolvingAPropertyExcludedFromExpressionsForDisplay_ThenNothingIsResolved()
    {
        // Arrange
        var (resolver, root) = CreateResolver();
        root.RawSource = "Password=s3cr3t";

        // Act
        var property = resolver.ResolveScopedDisplayableProperty("/RawSource", PathStyle.Canonical, root, FixedPermissions.Unrestricted);
        var scopedValue = resolver.ResolveScopedValue("RawSource", PathStyle.Canonical, root, FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(property);
        Assert.Null(scopedValue);
        Assert.NotNull(resolver.ResolveScopedProperty("/RawSource", PathStyle.Canonical, root, FixedPermissions.Unrestricted));
    }

    [Fact]
    public void WhenResolvingAPlainOrADerivedPropertyForDisplay_ThenOnlyTheDerivedOneIsResolved()
    {
        // Arrange
        var (resolver, root) = CreateResolver();

        // Act
        var plain = resolver.ResolveScopedDisplayableProperty("/PlainText", PathStyle.Canonical, root, FixedPermissions.Unrestricted);
        var derived = resolver.ResolveScopedValue("/DerivedText", PathStyle.Canonical, root, FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(plain);
        Assert.NotNull(resolver.ResolveScopedProperty("/PlainText", PathStyle.Canonical, root, FixedPermissions.Unrestricted));
        Assert.Equal("visible!", derived);
    }

    [Theory]
    [InlineData("/StateText", "visible state")]
    [InlineData("/InterfaceStateText", "visible interface state")]
    public void WhenResolvingAPlainPropertyWithStateForDisplay_ThenItsValueIsResolved(string path, string expected)
    {
        // Arrange
        var (resolver, root) = CreateResolver();

        // Act
        var value = resolver.ResolveScopedValue(path, PathStyle.Canonical, root, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal(expected, value);
    }

    private static (SubjectPathResolver Resolver, SecretConfigTestSubject Root) CreateResolver()
    {
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
        var root = new SecretConfigTestSubject(context) { SecretKey = "s3cr3t", PublicConfig = "visible" };
        return (new SubjectPathResolver(context, () => root), root);
    }
}
