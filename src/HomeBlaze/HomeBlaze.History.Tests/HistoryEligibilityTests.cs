using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.History.Abstractions;
using HomeBlaze.Services.Lifecycle;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.History.Tests;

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
        var allocated = MeasureCheckAllocations(property);

        // Assert
        Assert.Equal(0, allocated);
    }

    // The type decisions that recording one change makes.
    private static void Check(RegisteredSubjectProperty property)
    {
        property.HasHistory();
        HistoryEligibility.IsRecordedAsJson(property.Type);
        HistoryColumns.GetValueColumnFor(property.Type);
        HistoryColumns.IsUlongProperty(property.Type);
    }

    // A GC from a parallel test can make the runtime rebuild a cache it trims or holds weakly, which allocates once in
    // whichever measurement it falls into; only an allocation in every round comes from the check.
    private static long MeasureCheckAllocations(RegisteredSubjectProperty property)
    {
        var allocated = long.MaxValue;
        for (var round = 0; round < 3 && allocated > 0; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var iteration = 0; iteration < 100; iteration++)
            {
                Check(property);
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        return allocated;
    }

    private static RegisteredSubjectProperty GetRegisteredProperty(string propertyName)
    {
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);

        var subject = new EligibilityTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        return registered.TryGetProperty(propertyName)!;
    }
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
