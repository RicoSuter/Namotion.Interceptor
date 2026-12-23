using System.Text.Json;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Tests.Json;

public class JsonValueConverterTests
{
    [Theory]
    [InlineData("12.5", "12.5")]
    [InlineData("\"12.5\"", "12.5")]
    [InlineData("\"-1e3\"", "-1000")]
    [InlineData("-3", "-3")]
    public void WhenNumberFits_ThenItIsADecimal(string json, string expected)
    {
        // Act & Assert
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), AssertValue(json, VirtualDataType.Number));
    }

    [Theory]
    [InlineData("\"1,5\"")]
    [InlineData("\"1'000\"")]
    [InlineData("\"12 W\"")]
    [InlineData("\"\"")]
    [InlineData("1e40")]
    [InlineData("true")]
    public void WhenNumberDoesNotFit_ThenItIsAnError(string json)
    {
        // Act & Assert
        AssertError(json, VirtualDataType.Number);
    }

    [Theory]
    [InlineData("1e40", true)]
    [InlineData("\"1e40\"", true)]
    [InlineData("\"-1e400\"", true)]
    [InlineData("\"NaN\"", false)]
    [InlineData("\"12 W\"", false)]
    public void WhenANumberIsOutOfRange_ThenTheErrorIsTheSameAsTextAndAsNumber(string json, bool isOutOfRange)
    {
        // Act
        var error = AssertError(json, VirtualDataType.Number);

        // Assert
        Assert.Equal(isOutOfRange, error == "The number is too large or too precise.");
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    [InlineData("1", true)]
    public void WhenBooleanFits_ThenItIsABoolean(string json, bool expected)
    {
        // Act & Assert
        Assert.Equal(expected, AssertValue(json, VirtualDataType.Boolean));
    }

    [Theory]
    [InlineData("2")]
    [InlineData("\"true\"")]
    public void WhenBooleanDoesNotFit_ThenItIsAnError(string json)
    {
        // Act & Assert
        AssertError(json, VirtualDataType.Boolean);
    }

    [Theory]
    [InlineData("\"x\"", "x")]
    [InlineData("12.50", "12.50")]
    [InlineData("true", "true")]
    [InlineData("false", "false")]
    public void WhenTextIsRead_ThenItIsTheTextOrRawJson(string json, string expected)
    {
        // Act & Assert
        Assert.Equal(expected, AssertValue(json, VirtualDataType.Text));
    }

    public static TheoryData<string, TimeSpan> FittingDurations() => new()
    {
        { "525580", new TimeSpan(6, 1, 59, 40) },
        { "922337203685.4775807", TimeSpan.MaxValue },
        { "-922337203685.4775808", TimeSpan.MinValue }
    };

    [Theory]
    [MemberData(nameof(FittingDurations))]
    public void WhenDurationIsANumber_ThenItIsInSeconds(string json, TimeSpan expected)
    {
        // Act & Assert
        Assert.Equal(expected, AssertValue(json, VirtualDataType.Duration));
    }

    [Theory]
    [InlineData("1e30")]
    [InlineData("7e28")]
    [InlineData("922337203685.4776")]
    [InlineData("-922337203685.4776")]
    [InlineData("true")]
    public void WhenDurationDoesNotFit_ThenItIsAnError(string json)
    {
        // Act & Assert
        AssertError(json, VirtualDataType.Duration);
    }

    public static TheoryData<string, TimeSpan> IsoDurations() => new()
    {
        { "PT1H30M", new TimeSpan(1, 30, 0) },
        { "P1DT2H", new TimeSpan(1, 2, 0, 0) },
        { "PT0.5S", TimeSpan.FromMilliseconds(500) },
        { "P2D", TimeSpan.FromDays(2) },
        { "PT90S", TimeSpan.FromSeconds(90) },
        { "P1DT1H1M1.25S", new TimeSpan(1, 1, 1, 1, 250) },
        { "-PT30S", TimeSpan.FromSeconds(-30) },
        { "PT922337203685.4775807S", TimeSpan.MaxValue },
        { "-PT922337203685.4775808S", TimeSpan.MinValue }
    };

    [Theory]
    [MemberData(nameof(IsoDurations))]
    public void WhenDurationIsIsoText_ThenItIsTheDuration(string text, TimeSpan expected)
    {
        // Act & Assert
        Assert.Equal(expected, AssertValue($"\"{text}\"", VirtualDataType.Duration));
    }

    public static TheoryData<string, TimeSpan> ConstantDurations() => new()
    {
        { "1.05:07:29", new TimeSpan(1, 5, 7, 29) },
        { "00:00:30", TimeSpan.FromSeconds(30) },
        { "00:00:00.5", TimeSpan.FromMilliseconds(500) },
        { "-00:01:00", TimeSpan.FromMinutes(-1) },
        { "10675199.02:48:05.4775807", TimeSpan.MaxValue }
    };

    [Theory]
    [MemberData(nameof(ConstantDurations))]
    public void WhenDurationIsConstantText_ThenItIsTheDuration(string text, TimeSpan expected)
    {
        // Act & Assert
        Assert.Equal(expected, AssertValue($"\"{text}\"", VirtualDataType.Duration));
    }

    [Theory]
    [InlineData("P1Y")]
    [InlineData("P2M")]
    [InlineData("P1Y2M3D")]
    [InlineData("P1MT1H")]
    public void WhenIsoDurationHasYearsOrMonths_ThenItIsAnError(string text)
    {
        // Act
        var error = AssertError($"\"{text}\"", VirtualDataType.Duration);

        // Assert
        Assert.Equal("The duration has years or months, which have no fixed length. Use days instead, such as P30D.", error);
    }

    [Theory]
    [InlineData("P")]
    [InlineData("PT")]
    [InlineData("P1DT")]
    [InlineData("P1W")]
    [InlineData("PT1.5M")]
    [InlineData("PT1M1H")]
    [InlineData("P1H")]
    [InlineData("PT1D")]
    [InlineData("PT1S2S")]
    [InlineData("PTT1S")]
    [InlineData("PT.5S")]
    [InlineData("PT1.S")]
    [InlineData("PT1")]
    [InlineData("pt1s")]
    [InlineData("PT1,5S")]
    [InlineData("P-1D")]
    public void WhenIsoDurationIsMalformed_ThenItIsAnError(string text)
    {
        // Act
        var error = AssertError($"\"{text}\"", VirtualDataType.Duration);

        // Assert
        Assert.StartsWith("The text is not", error);
    }

    [Theory]
    [InlineData("PT922337203685.4775808S")]
    [InlineData("-PT922337203685.4775809S")]
    [InlineData("P10675200D")]
    [InlineData("P99999999999999999999999999999999D")]
    [InlineData("P10675199DT10675199H")]
    public void WhenIsoDurationIsOutOfRange_ThenItIsTooLarge(string text)
    {
        // Act
        var error = AssertError($"\"{text}\"", VirtualDataType.Duration);

        // Assert
        Assert.Equal("The duration is too large.", error);
    }

    [Theory]
    [InlineData("30")]
    [InlineData("1.05")]
    [InlineData("01:30")]
    [InlineData("24:00:00")]
    [InlineData("00:60:00")]
    [InlineData("10675199.02:48:05.4775808")]
    [InlineData("1 day")]
    [InlineData("")]
    public void WhenDurationTextHasNoKnownForm_ThenItIsAnError(string text)
    {
        // Act
        var error = AssertError($"\"{text}\"", VirtualDataType.Duration);

        // Assert
        Assert.StartsWith("The text is not a duration.", error);
    }

    [Theory]
    [InlineData("\"2026-12-20T14:00:00Z\"")]
    [InlineData("\"2026-12-20T15:00:00+01:00\"")]
    public void WhenDateTimeHasAnOffset_ThenItIsTheInstant(string json)
    {
        // Act & Assert
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 14, 0, 0, TimeSpan.Zero), AssertValue(json, VirtualDataType.DateTime));
    }

    [Theory]
    [InlineData("\"2026-12-20T14:00:00\"")]
    [InlineData("\"2026-12-20\"")]
    [InlineData("\"yesterday\"")]
    [InlineData("1766239200")]
    public void WhenDateTimeDoesNotFit_ThenItIsAnError(string json)
    {
        // Act & Assert
        AssertError(json, VirtualDataType.DateTime);
    }

    [Theory]
    [InlineData(VirtualDataType.Number)]
    [InlineData(VirtualDataType.Boolean)]
    [InlineData(VirtualDataType.Text)]
    [InlineData(VirtualDataType.Duration)]
    [InlineData(VirtualDataType.DateTime)]
    public void WhenJsonIsNull_ThenThereIsNoValueAndNoError(VirtualDataType dataType)
    {
        // Act & Assert
        Assert.Null(AssertValue("null", dataType));
    }

    [Theory]
    [InlineData("[1]", VirtualDataType.Number)]
    [InlineData("[]", VirtualDataType.Boolean)]
    [InlineData("[\"a\"]", VirtualDataType.Text)]
    [InlineData("[1]", VirtualDataType.Duration)]
    [InlineData("[]", VirtualDataType.DateTime)]
    public void WhenResultIsAnArray_ThenTheErrorSuggestsAnIndex(string json, VirtualDataType dataType)
    {
        // Act & Assert
        var error = AssertError(json, dataType);
        Assert.Contains("[0]", error);
    }

    [Theory]
    [InlineData(VirtualDataType.Number)]
    [InlineData(VirtualDataType.Boolean)]
    [InlineData(VirtualDataType.Text)]
    [InlineData(VirtualDataType.Duration)]
    [InlineData(VirtualDataType.DateTime)]
    public void WhenResultIsAnObject_ThenItIsAnError(VirtualDataType dataType)
    {
        // Act & Assert
        AssertError("{}", dataType);
    }

    [Theory]
    [InlineData(VirtualDataType.Number)]
    [InlineData(VirtualDataType.Text)]
    [InlineData(VirtualDataType.Duration)]
    [InlineData(VirtualDataType.DateTime)]
    public void WhenTextIsNotValidUtf16_ThenItIsAnErrorAndDoesNotThrow(VirtualDataType dataType)
    {
        // Act & Assert
        AssertError("\"\\ud800\"", dataType);
    }

    [Fact]
    public void WhenTextIsLong_ThenTheErrorDoesNotRepeatIt()
    {
        // Arrange
        var text = new string('x', 500);

        // Act & Assert
        var error = AssertError($"\"{text}\"", VirtualDataType.Number);
        Assert.DoesNotContain(text, error);
    }

    [Fact]
    public void WhenValueIsConverted_ThenItDoesNotUseTheDocument()
    {
        // Arrange
        var document = JsonDocument.Parse("\"text\"");
        var success = JsonValueConverter.TryConvert(document.RootElement, VirtualDataType.Text, out var value, out _);

        // Act
        document.Dispose();

        // Assert
        Assert.True(success);
        Assert.Equal("text", value);
    }

    private static object? AssertValue(string json, VirtualDataType dataType)
    {
        using var document = JsonDocument.Parse(json);

        var success = JsonValueConverter.TryConvert(document.RootElement, dataType, out var value, out var error);

        Assert.True(success);
        Assert.Null(error);
        return value;
    }

    private static string AssertError(string json, VirtualDataType dataType)
    {
        using var document = JsonDocument.Parse(json);

        var success = JsonValueConverter.TryConvert(document.RootElement, dataType, out var value, out var error);

        Assert.False(success);
        Assert.Null(value);
        Assert.False(string.IsNullOrWhiteSpace(error));
        return error;
    }
}
