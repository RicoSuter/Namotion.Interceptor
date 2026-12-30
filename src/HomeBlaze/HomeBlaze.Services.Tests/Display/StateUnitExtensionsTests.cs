using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Services.Display;
using HomeBlaze.Services.Lifecycle;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests.Display;

public class StateUnitExtensionsTests
{
    internal static IInterceptorSubjectContext CreateContext()
    {
        return InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
    }

    [Theory]
    [InlineData(StateUnit.Watt, 0, "0 W")]
    [InlineData(StateUnit.Kilometer, 0, "0 km")]
    [InlineData(StateUnit.Meter, 0, "0 m")]
    [InlineData(StateUnit.KilowattHour, 0, "0 kWh")]
    [InlineData(StateUnit.Byte, 0, "0 B")]
    [InlineData(StateUnit.Watt, 500, "500 W")]
    [InlineData(StateUnit.Watt, 1500, "1.5 kW")]
    [InlineData(StateUnit.Watt, 1000, "1 kW")]
    [InlineData(StateUnit.Watt, 1234, "1.23 kW")]
    [InlineData(StateUnit.Kilowatt, 0.5, "500 W")]
    [InlineData(StateUnit.Kilowatt, 0.001, "1 W")]
    [InlineData(StateUnit.Kilowatt, 5, "5 kW")]
    [InlineData(StateUnit.VoltAmpere, 880.26, "880.26 VA")]
    [InlineData(StateUnit.VoltAmpere, 1500, "1.5 kVA")]
    [InlineData(StateUnit.VoltAmpereReactive, 500, "500 var")]
    [InlineData(StateUnit.VoltAmpereReactive, 1500, "1.5 kvar")]
    [InlineData(StateUnit.VoltAmpereHour, 2500, "2.5 kVAh")]
    [InlineData(StateUnit.VoltAmpereReactiveHour, 2500, "2.5 kvarh")]
    [InlineData(StateUnit.AmpereHour, 50, "50 Ah")]
    [InlineData(StateUnit.AmpereHour, 1500, "1.5 kAh")]
    [InlineData(StateUnit.WattPerSquareMeter, 850, "850 W/m²")]
    [InlineData(StateUnit.DecibelMilliwatt, -75, "-75 dBm")]
    [InlineData(StateUnit.DecibelMilliwatt, -1500, "-1500 dBm")]
    [InlineData(StateUnit.KilometerPerHour, 87.5, "87.5 km/h")]
    [InlineData(StateUnit.Bar, 2.9, "2.9 bar")]
    [InlineData(StateUnit.PartsPerMillion, 612, "612 ppm")]
    [InlineData(StateUnit.MicrogramPerCubicMeter, 12.5, "12.5 µg/m³")]
    [InlineData(StateUnit.Megahertz, 80, "80 MHz")]
    [InlineData(StateUnit.WattHour, 10500, "10.5 kWh")]
    [InlineData(StateUnit.WattHour, 500, "500 Wh")]
    [InlineData(StateUnit.KilowattHour, 0.8, "800 Wh")]
    [InlineData(StateUnit.KilowattHour, 5, "5 kWh")]
    [InlineData(StateUnit.Meter, 1500, "1.5 km")]
    [InlineData(StateUnit.Meter, 0.5, "500 mm")]
    [InlineData(StateUnit.Meter, 50, "50 m")]
    [InlineData(StateUnit.Millimeter, 1500, "1.5 m")]
    [InlineData(StateUnit.Millimeter, 500, "500 mm")]
    [InlineData(StateUnit.Kilometer, 0.3, "300 m")]
    [InlineData(StateUnit.Kilometer, 5, "5 km")]
    [InlineData(StateUnit.Ampere, 5, "5 A")]
    [InlineData(StateUnit.Ampere, 0.5, "500 mA")]
    [InlineData(StateUnit.Milliampere, 1500, "1.5 A")]
    [InlineData(StateUnit.Milliampere, 500, "500 mA")]
    [InlineData(StateUnit.Byte, 500, "500 B")]
    [InlineData(StateUnit.Byte, 1500, "1.5 kB")]
    [InlineData(StateUnit.Byte, 1500000, "1.5 MB")]
    [InlineData(StateUnit.Byte, 1500000000, "1.5 GB")]
    [InlineData(StateUnit.Kilobyte, 1500, "1.5 MB")]
    [InlineData(StateUnit.Kilobyte, 500, "500 kB")]
    [InlineData(StateUnit.KilobytePerSecond, 1500, "1.5 MB/s")]
    [InlineData(StateUnit.KilobytePerSecond, 500, "500 kB/s")]
    [InlineData(StateUnit.MegabitPerSecond, 100, "100 Mbit/s")]
    [InlineData(StateUnit.MegabitPerSecond, 2500, "2.5 Gbit/s")]
    [InlineData(StateUnit.MegabitPerSecond, 0.03436, "34.36 kbit/s")]
    [InlineData(StateUnit.MegabitPerSecond, 0.000128, "128 bit/s")]
    [InlineData(StateUnit.Volt, 230, "230 V")]
    [InlineData(StateUnit.DegreeCelsius, 23.5, "23.5°C")]
    [InlineData(StateUnit.Kelvin, 1.5, "1.5 K")]
    [InlineData(StateUnit.Minute, 30, "30 min")]
    [InlineData(StateUnit.Hour, 1234, "1234 h")]
    [InlineData(StateUnit.Watt, 1225, "1.23 kW")]
    [InlineData(StateUnit.Watt, -1225, "-1.23 kW")]
    [InlineData(StateUnit.DegreeCelsius, 21.125, "21.13°C")]
    [InlineData(StateUnit.DegreeCelsius, -0.004, "0°C")]
    public void WhenFormatWithUnit_ThenAutoScalesCorrectly(StateUnit unit, double value, string expected)
    {
        // Act
        var result = StateUnitExtensions.FormatWithUnit(Convert.ToDecimal(value), unit);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(StateUnit.WattHour, 12345, "kWh", 0.001)]
    [InlineData(StateUnit.WattHour, -12345, "kWh", 0.001)]
    [InlineData(StateUnit.WattHour, 500, "Wh", 1)]
    [InlineData(StateUnit.KilowattHour, 0.5, "Wh", 1000)]
    [InlineData(StateUnit.Byte, 1500000, "MB", 0.000001)]
    public void WhenAUnitOfAFamilyIsScaled_ThenItGetsTheLargestUnitInWhichTheValueIsAtLeastOne(
        StateUnit unit, double magnitude, string expectedSuffix, double expectedFactor)
    {
        // Act
        var isScaled = StateUnitExtensions.TryGetScaledUnit(unit, Convert.ToDecimal(magnitude), out var suffix, out var factor);

        // Assert
        Assert.True(isScaled);
        Assert.Equal(expectedSuffix, suffix);
        Assert.Equal(Convert.ToDecimal(expectedFactor), factor);
    }

    [Theory]
    [InlineData(StateUnit.Kilometer, "km")]
    [InlineData(StateUnit.Meter, "m")]
    [InlineData(StateUnit.Millimeter, "mm")]
    [InlineData(StateUnit.Watt, "W")]
    [InlineData(StateUnit.KilowattHour, "kWh")]
    public void WhenAZeroIsScaled_ThenItStaysInTheUnitOfTheProperty(StateUnit unit, string expectedSuffix)
    {
        // Act
        var isScaled = StateUnitExtensions.TryGetScaledUnit(unit, 0m, out var suffix, out var factor);

        // Assert
        Assert.True(isScaled);
        Assert.Equal(expectedSuffix, suffix);
        Assert.Equal(1m, factor);
    }

    [Fact]
    public void WhenAValueIsTooLargeToConvert_ThenItGetsTheLargestUnitOfItsFamily()
    {
        // Act
        var isScaled = StateUnitExtensions.TryGetScaledUnit(StateUnit.Kilobyte, decimal.MaxValue, out var suffix, out _);

        // Assert
        Assert.True(isScaled);
        Assert.Equal("GB", suffix);
    }

    [Fact]
    public void WhenAUnitHasNoFamily_ThenItIsNotScaled()
    {
        // Act
        var isScaled = StateUnitExtensions.TryGetScaledUnit(StateUnit.DegreeCelsius, 1000m, out _, out var factor);

        // Assert
        Assert.False(isScaled);
        Assert.Equal(1m, factor);
    }

    [Theory]
    [InlineData(0.756, "75.6%")]
    [InlineData(0.75, "75%")]
    [InlineData(0.0, "0%")]
    [InlineData(1.0, "100%")]
    [InlineData(0.33333, "33.3%")]
    public void WhenDisplayValueIsPercent_ThenFormatsWithOneDecimalPlace(double value, string expected)
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Ratio))!;

        // Act
        var result = property.GetPropertyDisplayValue(value);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("0.756", "75.6%")]
    [InlineData("0.75", "75%")]
    [InlineData("0", "0%")]
    [InlineData("1", "100%")]
    [InlineData("0.33333", "33.3%")]
    [InlineData("-0.25", "-25%")]
    [InlineData("0.1225", "12.3%")]
    [InlineData("-0.1225", "-12.3%")]
    public void WhenFractionIsFormattedAsPercent_ThenRoundsToOneDecimalPlace(string fraction, string expected)
    {
        // Act
        var result = StateUnitExtensions.FormatPercent(decimal.Parse(fraction, System.Globalization.CultureInfo.InvariantCulture));

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(3.14159, "3.14")]
    [InlineData(5.0, "5")]
    [InlineData(0.1, "0.1")]
    [InlineData(100.0, "100")]
    [InlineData(1.005, "1.01")]
    public void WhenDisplayValueIsUnitlessDouble_ThenFormatsTwoDecimalPlaces(double value, string expected)
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;

        // Act
        var result = property.GetPropertyDisplayValue(value);

        // Assert
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(1.5, "1500 ms")]
    [InlineData(0.1234, "123.4 ms")]
    [InlineData(60.0, "00:01:00")]
    [InlineData(3600.0, "1 h")]
    public void WhenDisplayValueIsTimeSpan_ThenFormatsCorrectly(double totalSeconds, string expected)
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;
        var value = TimeSpan.FromSeconds(totalSeconds);

        // Act
        var result = property.GetPropertyDisplayValue(value);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void WhenDisplayValueIsRecordArray_ThenRendersOneLinePerElement()
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;
        var value = new[] { new DisplayTestItem("First"), new DisplayTestItem("Second") };

        // Act
        var result = property.GetPropertyDisplayValue(value);

        // Assert
        Assert.Equal("DisplayTestItem { Name = First }\nDisplayTestItem { Name = Second }", result);
    }

    [Fact]
    public void WhenDisplayValueIsIntArray_ThenRendersOneLinePerElement()
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;

        // Act
        var result = property.GetPropertyDisplayValue(new[] { 1, 2, 3 });

        // Assert
        Assert.Equal("1\n2\n3", result);
    }

    [Fact]
    public void WhenFirstElementRendersEmpty_ThenLinesStaySeparated()
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;

        // Act
        var result = property.GetPropertyDisplayValue(new object[] { new System.Text.StringBuilder(), 2 });

        // Assert
        Assert.Equal("\n2", result);
    }

    [Fact]
    public void WhenADisplayValueOrAnElementHoldsASecretConfigurationValue_ThenItRendersEmpty()
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;
        var credentials = new SecretCredentials("admin", "s3cr3t");

        // Act
        var single = property.GetPropertyDisplayValue(credentials);
        var list = property.GetPropertyDisplayValue(new object[] { credentials, 2 });

        // Assert
        Assert.Equal("", single);
        Assert.Equal("\n2", list);
    }

    private sealed record SecretCredentials(string User, [property: Configuration(IsSecret = true)] string Password);

    [Fact]
    public void WhenDisplayValueIsByteArray_ThenRendersItsLength()
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;

        // Act
        var result = property.GetPropertyDisplayValue(new byte[] { 1, 2, 3 });

        // Assert
        Assert.Equal("3 bytes", result);
    }

    [Fact]
    public void WhenDisplayValueIsEmptyArray_ThenRendersEmptyString()
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;

        // Act
        var result = property.GetPropertyDisplayValue(Array.Empty<int>());

        // Assert
        Assert.Equal("", result);
    }

    [Fact]
    public void WhenDisplayValueHasNullElement_ThenRendersNullForThatElement()
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;

        // Act
        var result = property.GetPropertyDisplayValue(new object?[] { 1, null });

        // Assert
        Assert.Equal("1\nnull", result);
    }

    [Fact]
    public void WhenDisplayValueIsString_ThenRendersTheStringItself()
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;

        // Act
        var result = property.GetPropertyDisplayValue("Living Room");

        // Assert
        Assert.Equal("Living Room", result);
    }

    [Fact]
    public void WhenDateTimeOffsetAndTimeZoneResolved_ThenFormatsInThatZone()
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;
        var timeZone = new TimeZoneDisplayService();
        timeZone.SetResolved(
            TimeZonePreference.Specific("Test+2"),
            TimeZoneInfo.CreateCustomTimeZone("Test+2", TimeSpan.FromHours(2), "Test +2", "Test +2"));
        var value = new DateTimeOffset(2026, 6, 26, 10, 0, 0, TimeSpan.Zero);

        // Act
        var result = property.GetPropertyDisplayValue(value, timeZone);

        // Assert
        Assert.Contains("+02:00", result);
    }

    [Fact]
    public void WhenDateTimeOffsetAndTimeZoneUnresolved_ThenShowsPlaceholder()
    {
        // Arrange
        var context = CreateContext();
        var subject = new DisplayTestSubject(context);
        var registered = subject.TryGetRegisteredSubject()!;
        var property = registered.TryGetProperty(nameof(DisplayTestSubject.Rate))!;
        var timeZone = new TimeZoneDisplayService();
        var value = new DateTimeOffset(2026, 6, 26, 10, 0, 0, TimeSpan.Zero);

        // Act
        var result = property.GetPropertyDisplayValue(value, timeZone);

        // Assert
        Assert.Equal(timeZone.Placeholder, result);
    }

    [Theory]
    [InlineData(double.NaN, "NaN")]
    [InlineData(double.PositiveInfinity, "Infinity")]
    [InlineData(double.NegativeInfinity, "-Infinity")]
    public void WhenPercentValueIsNoFiniteNumber_ThenRendersItWithoutAUnit(double value, string expected)
    {
        // Arrange
        var property = GetRatioProperty();

        // Act
        var result = property.GetPropertyDisplayValue(value);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void WhenPercentValueIsText_ThenRendersTheTextItself()
    {
        // Arrange
        var property = GetRatioProperty();

        // Act
        var result = property.GetPropertyDisplayValue("offline");

        // Assert
        Assert.Equal("offline", result);
    }

    [Fact]
    public void WhenPercentValueIsTooLargeToScale_ThenRendersItWithoutAUnit()
    {
        // Arrange
        var property = GetRatioProperty();

        // Act
        var result = property.GetPropertyDisplayValue(decimal.MaxValue);

        // Assert
        Assert.Equal("79228162514264337593543950335", result);
    }

    [Theory]
    [InlineData(true, "Yes")]
    [InlineData(false, "No")]
    [InlineData(1234.567, "1234.57")]
    [InlineData("text", "text")]
    [InlineData(DayOfWeek.Monday, "Monday")]
    public void WhenValueHasNoProperty_ThenItIsFormattedWithoutAUnit(object value, string expected)
    {
        // Act
        var text = StateUnitExtensions.FormatDisplayValue(value);

        // Assert
        Assert.Equal(expected, text);
    }

    private static RegisteredSubjectProperty GetRatioProperty()
    {
        var subject = new DisplayTestSubject(CreateContext());
        return subject.TryGetRegisteredSubject()!.TryGetProperty(nameof(DisplayTestSubject.Ratio))!;
    }
}

[InterceptorSubject]
public partial class DisplayTestSubject
{
    [State(Unit = StateUnit.Percent)]
    public partial double Ratio { get; set; }

    [State]
    public partial double Rate { get; set; }
}

public sealed record DisplayTestItem(string Name);
