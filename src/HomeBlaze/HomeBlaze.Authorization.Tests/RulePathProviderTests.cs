using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Internal;
using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Recorder;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class RulePathProviderTests
{
    [Theory]
    [InlineData(nameof(PathTestSubject.Temperature), "Temperature@HomeBlaze:Metadata")]
    [InlineData(null, "HomeBlaze:Metadata")]
    public void WhenAMetadataMemberHasNoValue_ThenItIsNamedAsWithAValue(string? propertyName, string expectedSegment)
    {
        // Arrange
        var subject = new PathTestSubject(TestContext.Create()) { Name = "Pump" }.TryGetRegisteredSubject()!;
        var member = AddMetadataWithoutValue(subject, propertyName);

        // Act
        var isListed = new StateAttributePathProvider().TryGetPropertySegment(member, out _);
        var isNamed = RulePathProvider.Instance.TryGetPropertySegment(member, out var segment);

        // Assert
        Assert.Null(member.GetValue());
        Assert.False(isListed);
        Assert.True(isNamed);
        Assert.Equal(expectedSegment, segment);
    }

    [Theory]
    [InlineData(nameof(PartlyPublishedThing.Published))]
    [InlineData(nameof(PartlyPublishedThing.Unpublished))]
    public void WhenAStateIsNamed_ThenItsMetadataIsNotReadAndItsPathDoesNotDependOnPublishedChanges(string propertyName)
    {
        // Arrange
        var member = new PartlyPublishedThing(TestContext.Create().WithReadPropertyRecorder()).TryGetRegisteredSubject()!.TryGetProperty(propertyName)!;
        var scope = ReadPropertyRecorder.Start();

        // Act
        var isNamed = RulePathProvider.Instance.TryGetPropertySegment(member, out var segment);
        var reads = scope.GetPropertiesAndDispose();

        // Assert
        Assert.True(isNamed);
        Assert.Equal(propertyName, segment);
        Assert.Empty(reads);
    }

    [Fact]
    public void WhenAnAttributeIsNoState_ThenItIsNamedWithItsPropertyAndNotLikeASiblingProperty()
    {
        // Arrange
        var thing = new PathTestSubject(TestContext.Create()) { Name = "Pump" };
        var temperature = thing.TryGetRegisteredSubject()!.TryGetProperty(nameof(PathTestSubject.Temperature))!;
        var unit = temperature.AddAttribute("Name", typeof(string), _ => "Celsius", null);
        var provider = RulePathProvider.Instance;

        // Act
        var path = unit.TryGetPath(provider, thing);
        var resolved = provider.TryGetPropertyFromPath(thing.TryGetRegisteredSubject()!, "Name");

        // Assert
        Assert.Equal("Temperature@Name", path);
        Assert.Equal(nameof(PathTestSubject.Name), resolved?.Property.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenARoleDeniesReadingAnAttributeDeclaredInCSharp_ThenItsPathIsPropertyAtAttribute(bool deniesUnit)
    {
        // Arrange
        var context = TestContext.Create();
        var thing = new PathTestSubject(context) { Temperature = 21m, Temperature_Unit = "C" };
        var unit = thing.TryGetRegisteredSubject()!.TryGetProperty(nameof(PathTestSubject.Temperature_Unit))!;
        var role = new Role
        {
            Includes = [BuiltInRoles.OperatorName],
            Deny = deniesUnit ? [new PermissionRule { Paths = ["Thing/Temperature@Unit"], Actions = [PermissionAction.Read] }] : []
        };
        var root = new TestRoot(context)
        {
            Children = new Dictionary<string, IInterceptorSubject>
            {
                ["Thing"] = thing,
                ["Authorization"] = new Authorization { Roles = new Dictionary<string, Role> { ["nounit"] = role } }
            }
        };
        using var service = new AuthorizationService(context, () => root);

        // Act
        var segment = RulePathProvider.Instance.TryGetPropertySegment(unit, out var name) ? name : null;
        var result = service.GetPolicy(["nounit"]);

        // Assert
        Assert.Equal("Temperature@Unit", segment);
        Assert.Null(result.Error);
        Assert.Equal(!deniesUnit, result.Policy.CanRead(unit));
    }

    [Fact]
    public void WhenTheAttributedPropertyIsAddedLater_ThenTheAttributeIsNamedOnceItResolves()
    {
        // Arrange
        var subject = new PathTestSubject(TestContext.Create()).TryGetRegisteredSubject()!;
        var unit = subject.AddProperty("Speed_Unit", typeof(string), _ => "rpm", null, new PropertyAttributeAttribute("Speed", "Unit"));
        var provider = RulePathProvider.Instance;
        var isNamedBefore = provider.TryGetPropertySegment(unit, out _);

        // Act
        subject.AddProperty("Speed", typeof(decimal), _ => 1m, null);
        var isNamed = provider.TryGetPropertySegment(unit, out var segment);
        provider.TryGetPropertySegment(unit, out var repeatedSegment);

        // Assert
        Assert.False(isNamedBefore);
        Assert.True(isNamed);
        Assert.Equal("Speed@Unit", segment);
        Assert.Same(segment, repeatedSegment);
    }

    // Removed metadata stays registered with a null value, as the registry cannot remove a property.
    private static RegisteredSubjectProperty AddMetadataWithoutValue(RegisteredSubject subject, string? propertyName)
    {
        var type = typeof(ImmutableDictionary<string, JsonElement>);
        return propertyName is null
            ? subject.AddProperty(KnownAttributes.Metadata, type, _ => null, null)
            : subject.TryGetProperty(propertyName)!.AddAttribute(KnownAttributes.Metadata, type, _ => null, null);
    }
}
