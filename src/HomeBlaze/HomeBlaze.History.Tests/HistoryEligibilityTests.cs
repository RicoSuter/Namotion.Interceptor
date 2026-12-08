using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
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
    [Fact]
    public void WhenPropertyIsRecordableScalarState_ThenHasHistoryIsTrue()
    {
        // Arrange
        var property = GetRegisteredProperty(nameof(EligibilityTestSubject.Temperature));

        // Act
        var result = property.HasHistory();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void WhenPropertyIsNotState_ThenHasHistoryIsFalse()
    {
        // Arrange
        var property = GetRegisteredProperty(nameof(EligibilityTestSubject.NotState));

        // Act
        var result = property.HasHistory();

        // Assert
        Assert.False(result);
    }

    [Theory]
    [InlineData(typeof(double), false)]
    [InlineData(typeof(GeoCoordinate?), true)]
    [InlineData(typeof(UnmarkedValue), false)]
    [InlineData(typeof(DateTime), false)]
    public void WhenTypeIsChecked_ThenIsRecordedAsJsonIsTrueOnlyForNonScalars(Type type, bool expected)
    {
        // Act
        var result = HistoryEligibility.IsRecordedAsJson(type);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void WhenStatePropertyCanContainSubjects_ThenHasHistoryIsFalse()
    {
        // Arrange
        var property = GetRegisteredProperty(nameof(EligibilityTestSubject.Child));

        // Act
        var result = property.HasHistory();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void WhenStatePropertyTypeIsNotRecordable_ThenHasHistoryIsFalse()
    {
        // Arrange
        var property = GetRegisteredProperty(nameof(EligibilityTestSubject.Marker));

        // Act
        var result = property.HasHistory();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void WhenTypeIsHistorizable_ThenHasHistoryIsTrue()
    {
        // Arrange
        var property = GetRegisteredProperty(nameof(EligibilityTestSubject.Marked));

        // Act
        var result = property.HasHistory();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void WhenNullableOfHistorizableType_ThenHasHistoryIsTrue()
    {
        // Arrange
        var property = GetRegisteredProperty(nameof(EligibilityTestSubject.Location));

        // Act
        var result = property.HasHistory();

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void WhenTypeIsNotHistorizable_ThenHasHistoryIsFalse()
    {
        // Arrange
        var property = GetRegisteredProperty(nameof(EligibilityTestSubject.Unmarked));

        // Act
        var result = property.HasHistory();

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void WhenStateIsNotHistorized_ThenHasHistoryIsFalse()
    {
        // Arrange
        var property = GetRegisteredProperty(nameof(EligibilityTestSubject.Noise));

        // Act
        var result = property.HasHistory();

        // Assert
        Assert.False(result);
    }

    [Theory]
    [InlineData(typeof(double), true)]
    [InlineData(typeof(MarkedValue?), true)]
    [InlineData(typeof(UnmarkedValue), false)]
    [InlineData(typeof(HistorizableBase), true)]
    [InlineData(typeof(DerivedFromHistorizable), false)]
    public void WhenCheckingType_ThenIsHistorizableTypeMatches(Type type, bool expected)
    {
        // Act
        var result = HistoryEligibility.IsHistorizableType(type);

        // Assert
        Assert.Equal(expected, result);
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
    public partial MarkedValue Marked { get; set; }

    [State]
    public partial GeoCoordinate? Location { get; set; }

    [State]
    public partial UnmarkedValue Unmarked { get; set; }

    [State(IsHistorized = false)]
    public partial double Noise { get; set; }
}

[Historizable]
public readonly record struct MarkedValue(int Count);

public readonly record struct UnmarkedValue(int Count);

[Historizable]
public class HistorizableBase { }

public class DerivedFromHistorizable : HistorizableBase { }
