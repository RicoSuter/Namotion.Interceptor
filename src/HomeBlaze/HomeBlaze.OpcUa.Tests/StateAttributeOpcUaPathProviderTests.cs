using HomeBlaze.Authorization;
using HomeBlaze.OpcUa.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;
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
        var isExposed = _provider.TryGetPropertySegment(GetProperty(root, nameof(ExposureTestRoot.Temperature)), out var segment);

        // Assert
        Assert.True(isExposed);
        Assert.Equal(nameof(ExposureTestRoot.Temperature), segment);
    }

    [Fact]
    public void WhenPropertyIsNeitherStateNorHoldsSubjects_ThenHasNoSegment()
    {
        // Arrange
        var root = CreateRoot();

        // Act
        var isExposed = _provider.TryGetPropertySegment(GetProperty(root, nameof(ExposureTestRoot.Plain)), out var segment);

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
        var isExposed = _provider.TryGetPropertySegment(GetProperty(root, nameof(ExposureTestRoot.Children)), out var segment);

        // Assert
        Assert.True(isExposed);
        Assert.Equal(nameof(ExposureTestRoot.Children), segment);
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

    [Fact]
    public void WhenPropertyBelongsToUser_ThenHasNoSegment()
    {
        // Arrange
        var root = CreateRoot();
        var user = new User();
        root.Children = new Dictionary<string, IInterceptorSubject>(root.Children) { ["user"] = user };
        var registeredUser = user.TryGetRegisteredSubject()!;

        // Act & Assert
        Assert.NotEmpty(registeredUser.Properties);
        Assert.All(registeredUser.Properties, property => Assert.False(_provider.TryGetPropertySegment(property, out _)));
    }

    [Theory]
    [InlineData(nameof(ExposureTestRoot.Authorization))]
    [InlineData(nameof(ExposureTestRoot.Roles))]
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

    [Fact]
    public void WhenResolvingPathBelowChildOfHiddenSubject_ThenResolvesNothing()
    {
        // Arrange
        var root = CreateRoot();
        var hidden = new HiddenTestSubject
        {
            Children = new Dictionary<string, MemberTestSubject> { ["admin"] = new() { Name = "Admin" } }
        };
        var plain = new MemberTestSubject { Name = "Plain" };
        root.Children = new Dictionary<string, IInterceptorSubject>(root.Children) { ["hidden"] = hidden, ["plain"] = plain };
        var registeredRoot = root.TryGetRegisteredSubject()!;

        // Act
        var hiddenResolved = _provider.TryGetPropertyFromPath(registeredRoot, "Children[hidden].Children[admin].Name");
        var plainResolved = _provider.TryGetPropertyFromPath(registeredRoot, "Children[plain].Name");

        // Assert
        Assert.Null(hiddenResolved);
        Assert.NotNull(plainResolved);
        Assert.Equal("Plain", plainResolved.Value.Property.GetValue());
    }

    [Fact]
    public void WhenAStateDoesNotPublishItsChanges_ThenItIsNotIncluded()
    {
        // Arrange
        var subject = new PartlyPublishedThing(TestContext.Create()).TryGetRegisteredSubject()!;

        // Act
        var includedProperties = subject.Properties.Where(_provider.IsPropertyIncluded).Select(property => property.Name).ToList();

        // Assert
        Assert.Contains(nameof(PartlyPublishedThing.Published), includedProperties);
        Assert.DoesNotContain(nameof(PartlyPublishedThing.Unpublished), includedProperties);
    }

    private static ExposureTestRoot CreateRoot()
    {
        var context = TestContext.Create();
        var authorization = new HomeBlaze.Authorization.Authorization();
        var root = new ExposureTestRoot(context)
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
