using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.OpcUa.Tests;

public class StateAttributeOpcUaPathProviderTests
{
    [Fact]
    public void WhenAStateDoesNotPublishItsChanges_ThenItIsNotIncluded()
    {
        // Arrange
        var subject = new PartlyPublishedThing(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry()).TryGetRegisteredSubject()!;
        var provider = new StateAttributeOpcUaPathProvider();

        // Act
        var includedProperties = subject.Properties.Where(provider.IsPropertyIncluded).Select(property => property.Name).ToList();

        // Assert
        Assert.Contains(nameof(PartlyPublishedThing.Published), includedProperties);
        Assert.DoesNotContain(nameof(PartlyPublishedThing.Unpublished), includedProperties);
    }
}
