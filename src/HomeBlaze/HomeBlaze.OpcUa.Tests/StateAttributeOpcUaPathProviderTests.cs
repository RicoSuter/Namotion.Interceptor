using HomeBlaze.Authorization;
using HomeBlaze.Services.Lifecycle;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Xunit;

namespace HomeBlaze.OpcUa.Tests;

public class StateAttributeOpcUaPathProviderTests
{
    private readonly StateAttributeOpcUaPathProvider _provider = new();

    [Fact]
    public void WhenPropertyIsState_ThenSegmentIsItsName()
    {
        // Arrange
        var root = CreateRoot();

        // Act
        var isExposed = _provider.TryGetPropertySegment(GetProperty(root, nameof(TestRoot.Temperature)), out var segment);

        // Assert
        Assert.True(isExposed);
        Assert.Equal(nameof(TestRoot.Temperature), segment);
    }

    [Fact]
    public void WhenPropertyIsNeitherStateNorHoldsSubjects_ThenHasNoSegment()
    {
        // Arrange
        var root = CreateRoot();

        // Act
        var isExposed = _provider.TryGetPropertySegment(GetProperty(root, nameof(TestRoot.Plain)), out var segment);

        // Assert
        Assert.False(isExposed);
        Assert.Null(segment);
    }

    [Fact]
    public void WhenPropertyHoldsOrdinarySubjects_ThenSegmentIsItsName()
    {
        // Arrange
        var root = CreateRoot();

        // Act
        var isExposed = _provider.TryGetPropertySegment(GetProperty(root, nameof(TestRoot.Children)), out var segment);

        // Assert
        Assert.True(isExposed);
        Assert.Equal(nameof(TestRoot.Children), segment);
    }

    [Fact]
    public void WhenPropertyBelongsToAuthorization_ThenHasNoSegment()
    {
        // Arrange
        var root = CreateRoot();
        var authorization = root.Children["authorization"].TryGetRegisteredSubject()!;

        // Act & Assert
        Assert.NotEmpty(authorization.Properties);
        Assert.All(authorization.Properties, property => Assert.False(_provider.TryGetPropertySegment(property, out _)));
    }

    [Fact]
    public void WhenPropertyBelongsToRole_ThenHasNoSegment()
    {
        // Arrange
        var root = CreateRoot();
        var role = root.Roles[0].TryGetRegisteredSubject()!;

        // Act & Assert
        Assert.NotEmpty(role.Properties);
        Assert.All(role.Properties, property => Assert.False(_provider.TryGetPropertySegment(property, out _)));
    }

    [Theory]
    [InlineData(nameof(TestRoot.Authorization))]
    [InlineData(nameof(TestRoot.Roles))]
    public void WhenPropertyTypeHoldsHiddenSubjects_ThenHasNoSegment(string propertyName)
    {
        // Arrange
        var root = CreateRoot();

        // Act
        var isExposed = _provider.TryGetPropertySegment(GetProperty(root, propertyName), out var segment);

        // Assert
        Assert.False(isExposed);
        Assert.Null(segment);
    }

    [Fact]
    public void WhenResolvingPathBelowHiddenSubject_ThenResolvesNothing()
    {
        // Arrange
        var root = CreateRoot();
        var registeredRoot = root.TryGetRegisteredSubject()!;
        var statusProperty = GetProperty(root.Children["authorization"], nameof(HomeBlaze.Authorization.Authorization.Status));

        // Act
        var path = statusProperty.TryGetPath(_provider, root);
        var resolved = _provider.TryGetPropertyFromPath(registeredRoot, "Children[authorization].Status");

        // Assert
        Assert.Null(path);
        Assert.Null(resolved);
    }

    private static TestRoot CreateRoot()
    {
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);

        var authorization = new HomeBlaze.Authorization.Authorization();
        var root = new TestRoot(context)
        {
            Temperature = 21.5,
            Authorization = authorization,
            Roles = [new Role()]
        };

        root.Children = new Dictionary<string, IInterceptorSubject> { ["authorization"] = authorization };
        return root;
    }

    private static RegisteredSubjectProperty GetProperty(IInterceptorSubject subject, string propertyName) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(propertyName)!;
}
