using HomeBlaze.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.Authorization.Abstractions.Tests;

public class MetadataTargetsTests
{
    [Theory]
    [InlineData("Missing")]
    [InlineData(KnownAttributes.Metadata)]
    [InlineData(nameof(MetadataTargetsTestSubject.Name) + "@" + KnownAttributes.Metadata)]
    public void WhenThePropertyCannotHaveMetadata_ThenTheAnswerIsNo(string propertyName)
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTargetsTestSubject();
        _ = new MetadataTargetsTestParent(context) { Child = child };
        var registration = child.TryGetRegisteredSubject()!;
        var propertyCount = registration.Properties.Length;

        // Act
        var canHaveMetadata = MetadataTargets.CanHaveMetadata(registration, propertyName);

        // Assert
        Assert.False(canHaveMetadata);
        Assert.Equal(propertyCount, registration.Properties.Length);
    }

    [Fact]
    public void WhenTheRegistrationIsStale_ThenItCannotHaveMetadata()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var child = new MetadataTargetsTestSubject();
        var parent = new MetadataTargetsTestParent(context) { Child = child };
        var staleRegistration = child.TryGetRegisteredSubject()!;
        parent.Child = null;
        parent.Child = child;

        // Act
        var canSubject = MetadataTargets.CanHaveMetadata(staleRegistration, null);
        var canProperty = MetadataTargets.CanHaveMetadata(staleRegistration, nameof(MetadataTargetsTestSubject.Name));

        // Assert
        Assert.False(canSubject);
        Assert.False(canProperty);
        Assert.True(MetadataTargets.CanHaveMetadata(child.TryGetRegisteredSubject()!, null));
    }
}

[InterceptorSubject]
public partial class MetadataTargetsTestSubject
{
    public partial string? Name { get; set; }

    [PropertyAttribute(nameof(Name), KnownAttributes.Metadata)]
    public partial string? Name_Metadata { get; set; }
}

[InterceptorSubject]
public partial class MetadataTargetsTestParent
{
    public partial MetadataTargetsTestSubject? Child { get; set; }
}
