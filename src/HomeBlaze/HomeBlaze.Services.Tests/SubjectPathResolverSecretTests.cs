using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Metadata;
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
    public void WhenResolvingASecretConfigurationPropertyForAnExpression_ThenNothingIsResolved()
    {
        // Arrange
        var (resolver, _) = CreateResolver();

        // Act
        var property = resolver.ResolveProperty("/SecretKey", PathStyle.Canonical);
        var value = resolver.ResolveValue("/SecretKey", PathStyle.Canonical);

        // Assert
        Assert.False(property!.IsExpressionReadable());
        Assert.Null(value);
    }

    [Fact]
    public void WhenResolvingANonSecretConfigurationPropertyForAnExpression_ThenItsValueIsResolved()
    {
        // Arrange
        var (resolver, _) = CreateResolver();

        // Act
        var property = resolver.ResolveProperty("/PublicConfig", PathStyle.Canonical);
        var value = resolver.ResolveValue("PublicConfig", PathStyle.Canonical);

        // Assert
        Assert.True(property!.IsExpressionReadable());
        Assert.Equal("visible", value);
    }

    [Fact]
    public void WhenResolvingAPropertyExcludedFromExpressionsForAnExpression_ThenNothingIsResolved()
    {
        // Arrange
        var (resolver, root) = CreateResolver();
        root.RawSource = "Password=s3cr3t";

        // Act
        var property = resolver.ResolveProperty("/RawSource", PathStyle.Canonical);
        var scopedValue = resolver.ResolveScopedValue("RawSource", PathStyle.Canonical, root);

        // Assert
        Assert.False(property!.IsExpressionReadable());
        Assert.Null(scopedValue);
        Assert.Null(resolver.ResolveValue("RawSource", PathStyle.Canonical));
    }

    [Fact]
    public void WhenResolvingAPlainOrADerivedPropertyForAnExpression_ThenOnlyTheDerivedOneIsResolved()
    {
        // Arrange
        var (resolver, _) = CreateResolver();

        // Act
        var plain = resolver.ResolveProperty("/PlainText", PathStyle.Canonical);
        var derived = resolver.ResolveValue("/DerivedText", PathStyle.Canonical);

        // Assert
        Assert.False(plain!.IsExpressionReadable());
        Assert.Equal("visible!", derived);
    }

    [Theory]
    [InlineData("/StateText", "visible state")]
    [InlineData("/InterfaceStateText", "visible interface state")]
    public void WhenResolvingAPlainPropertyWithStateForAnExpression_ThenItsValueIsResolved(string path, string expected)
    {
        // Arrange
        var (resolver, root) = CreateResolver();

        // Act
        var value = resolver.ResolveValue(path, PathStyle.Canonical);
        var scopedValue = resolver.ResolveScopedValue(path, PathStyle.Canonical, root);

        // Assert
        Assert.Equal(expected, value);
        Assert.Equal(expected, scopedValue);
    }

    [Theory]
    [InlineData("SecretKey", null)]
    [InlineData("RawSource", null)]
    [InlineData("PlainText", null)]
    [InlineData("PublicConfig", "visible")]
    [InlineData("DerivedText", "visible!")]
    [InlineData("StateText", "visible state")]
    public void WhenAPropertyIsResolvedForAViewerWithoutRestrictions_ThenOnlyAReadableOneIsResolved(string name, string? expected)
    {
        // Arrange
        var (resolver, root) = CreateResolver();
        root.RawSource = "Password=s3cr3t";
        var path = "/" + name;

        // Act
        var property = resolver.ResolveScopedReadableProperty(path, PathStyle.Canonical, root, FixedPermissions.Unrestricted);
        var value = resolver.ResolveScopedValue(path, root, FixedPermissions.Unrestricted);

        // Assert
        Assert.NotNull(resolver.ResolveScopedProperty(path, PathStyle.Canonical, root, FixedPermissions.Unrestricted));
        Assert.Equal(expected is not null, property is not null);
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
