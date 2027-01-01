using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services;
using Namotion.Devices.Nuki.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Xunit;

namespace Namotion.Devices.Nuki.Tests;

/// <summary>
/// Reads the property panel categories of representative Nuki members, the way the panel resolves them:
/// <c>RegisteredSubjectProperty.TryGetStateMetadata()</c> for state properties and
/// <c>RegisteredSubjectProperty.TryGetMethodMetadata()</c> for operations.
/// </summary>
public class NukiPropertyCategoryTests
{
    [Theory]
    [InlineData(nameof(NukiSmartLock.LockState), "Lock")]
    [InlineData("IsLocked", "Lock")]
    [InlineData(nameof(NukiSmartLock.DoorState), "Door")]
    [InlineData(nameof(NukiSmartLock.BatteryLevel), "Battery")]
    public async Task WhenALockStatePropertyHasACategory_ThenThePanelReadsIt(string propertyName, string expectedCategory)
    {
        // Arrange
        await using var test = new TestBridge();
        test.Merge(NukiFixtures.List);
        var property = test.Lock.TryGetRegisteredSubject()!.TryGetProperty(propertyName)!;

        // Act
        var category = property.TryGetStateMetadata()?.Category;

        // Assert
        Assert.Equal(expectedCategory, category);
    }

    [Fact]
    public async Task WhenTheLockIsRegistered_ThenIsBatteryLowIsTheWritableDiscreteClassPropertyAtTheContractPosition()
    {
        // Arrange
        await using var test = new TestBridge();
        test.Merge(NukiFixtures.List);

        // Act
        var property = test.Lock.TryGetRegisteredSubject()!.TryGetProperty(nameof(NukiSmartLock.IsBatteryLow))!;

        // Assert
        Assert.True(property.HasSetter);
        Assert.DoesNotContain(property.ReflectionAttributes, attribute => attribute is DerivedAttribute);
        var metadata = property.TryGetStateMetadata();
        Assert.Equal("Battery", metadata?.Category);
        Assert.True(metadata?.IsDiscrete);
        Assert.Equal(344, metadata?.Position);
    }

    [Theory]
    [InlineData("Lock", "Unlock", "Lock")]
    [InlineData("Opener", "OpenDoor", "Opener")]
    public async Task WhenAnOperationHasACategory_ThenThePanelReadsIt(string device, string operation, string expectedCategory)
    {
        // Arrange
        await using var test = new TestBridge();
        test.Merge(NukiFixtures.List);
        IInterceptorSubject subject = device == "Opener" ? test.Opener : test.Lock;
        var property = subject.TryGetRegisteredSubject()!.TryGetProperty(operation)!;

        // Act
        var category = property.TryGetMethodMetadata()?.Category;

        // Assert
        Assert.Equal(expectedCategory, category);
    }
}
