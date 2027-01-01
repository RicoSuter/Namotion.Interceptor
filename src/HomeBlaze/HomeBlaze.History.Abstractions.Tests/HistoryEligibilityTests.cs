using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Cameras.Abstractions;
using HomeBlaze.Services.Lifecycle;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.History.Abstractions.Tests;

public class HistoryEligibilityTests
{
    [Theory]
    [InlineData(nameof(EligibilityTestSubject.Temperature), true)]
    [InlineData(nameof(EligibilityTestSubject.Location), true)]
    [InlineData(nameof(EligibilityTestSubject.Level), true)]
    [InlineData(nameof(EligibilityTestSubject.NotState), false)]
    [InlineData(nameof(EligibilityTestSubject.Child), false)]
    [InlineData(nameof(EligibilityTestSubject.Marker), false)]
    [InlineData(nameof(EligibilityTestSubject.Noise), false)]
    [InlineData(nameof(EligibilityTestSubject.Unpublished), false)]
    public void WhenPropertyIsChecked_ThenHasHistoryMatches(string propertyName, bool expected)
    {
        // Arrange
        var property = GetRegisteredProperty(propertyName);

        // Act
        var result = property.HasHistory();

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(typeof(double), true, false)]
    [InlineData(typeof(double?), true, false)]
    [InlineData(typeof(EligibilityTestEnum?), true, false)]
    [InlineData(typeof(GeoCoordinate?), true, true)]
    [InlineData(typeof(MarkedValue?), true, true)]
    [InlineData(typeof(HistorizableBase), true, true)]
    [InlineData(typeof(DerivedFromHistorizable), false, false)]
    [InlineData(typeof(UnmarkedValue), false, false)]
    [InlineData(typeof(DateTime), false, false)]
    [InlineData(typeof(DateTime?), false, false)]
    [InlineData(typeof(UnmarkedValue?), false, false)]
    [InlineData(typeof(List<int>), false, false)]
    public void WhenTypeIsChecked_ThenIsHistorizableTypeAndIsRecordedAsJsonMatch(Type type, bool isHistorizable, bool isRecordedAsJson)
    {
        // Act
        var historizableResult = HistoryEligibility.IsHistorizableType(type);
        var recordedAsJsonResult = HistoryEligibility.IsRecordedAsJson(type);

        // Assert
        Assert.Equal(isHistorizable, historizableResult);
        Assert.Equal(isRecordedAsJson, recordedAsJsonResult);
    }

    [Theory]
    [InlineData(nameof(EligibilityTestSubject.Temperature))]
    [InlineData(nameof(EligibilityTestSubject.Level))]
    [InlineData(nameof(EligibilityTestSubject.Mode))]
    [InlineData(nameof(EligibilityTestSubject.Location))]
    [InlineData(nameof(EligibilityTestSubject.Marker))]
    public void WhenTypeDecisionsOfAChangeAreMadeRepeatedly_ThenNothingIsAllocated(string propertyName)
    {
        // Arrange
        var property = GetRegisteredProperty(propertyName);
        Check(property);

        // Act
        var allocated = AllocationTestHelpers.MeasureAllocatedBytes(() => Check(property));

        // Assert
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void WhenLatestImageIsRead_ThenItIsNotHistorized()
    {
        // Arrange
        var subject = new EligibilityTestCamera(CreateContext());
        var property = subject.TryGetRegisteredSubject()!.TryGetProperty(nameof(ICameraState.LatestImage))!;

        // Act
        var hasHistory = property.HasHistory();
        var state = property.TryGetAttribute(KnownAttributes.State)?.GetValue() as StateMetadata;

        // Assert: the image type is not historizable either, so the metadata is checked too
        Assert.False(hasHistory);
        Assert.False(state!.IsHistorized);
    }

    // The type decisions that recording one change makes.
    private static void Check(RegisteredSubjectProperty property)
    {
        property.HasHistory();
        HistoryEligibility.IsRecordedAsJson(property.Type);
        HistoryColumns.GetValueColumnFor(property.Type);
        HistoryColumns.IsUlongProperty(property.Type);
    }

    private static RegisteredSubjectProperty GetRegisteredProperty(string propertyName)
    {
        var subject = new EligibilityTestSubject(CreateContext());
        var registered = subject.TryGetRegisteredSubject()!;
        return registered.TryGetProperty(propertyName)!;
    }

    private static IInterceptorSubjectContext CreateContext() =>
        InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
}

[InterceptorSubject]
public partial class EligibilityTestSubject
{
    [State]
    public partial double Temperature { get; set; }

    public partial string? NotState { get; set; }

    [State]
    public partial EligibilityTestSubject? Child { get; set; }

    [State]
    public partial Guid Marker { get; set; }

    [State]
    public partial GeoCoordinate? Location { get; set; }

    [State]
    public partial double? Level { get; set; }

    [State]
    public partial EligibilityTestEnum? Mode { get; set; }

    [State(IsHistorized = false)]
    public partial double Noise { get; set; }

    public double Unpublished => 2;

    [Derived]
    [PropertyAttribute(nameof(Unpublished), KnownAttributes.State)]
    public StateMetadata Unpublished_State => new() { PublishesChanges = false };
}

[InterceptorSubject]
public partial class EligibilityTestCamera : ICameraState
{
    public partial Image? LatestImage { get; set; }
}

public enum EligibilityTestEnum
{
    On,
    Off
}

[Historizable]
public readonly record struct MarkedValue(int Count);

public readonly record struct UnmarkedValue(int Count);

[Historizable]
public class HistorizableBase { }

public class DerivedFromHistorizable : HistorizableBase { }
