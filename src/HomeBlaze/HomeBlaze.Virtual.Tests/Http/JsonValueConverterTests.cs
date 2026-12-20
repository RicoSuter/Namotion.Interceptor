using System.Text.Json;
using HomeBlaze.Virtual.Http;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Tests.Http;

public class JsonValueConverterTests
{
    [Theory]
    [InlineData("12.5", "12.5")]
    [InlineData("\"12.5\"", "12.5")]
    [InlineData("\"-1e3\"", "-1000")]
    [InlineData("-3", "-3")]
    public void WhenNumberFits_ThenItIsADecimal(string json, string expected)
    {
        // Arrange
        using var document = JsonDocument.Parse(json);

        // Act
        var success = JsonValueConverter.TryConvert(document.RootElement, VirtualDataType.Number, out var value, out var error);

        // Assert
        Assert.True(success);
        Assert.Null(error);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), value);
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
        // Arrange
        using var document = JsonDocument.Parse(json);

        // Act
        var success = JsonValueConverter.TryConvert(document.RootElement, VirtualDataType.Boolean, out var value, out var error);

        // Assert
        Assert.True(success);
        Assert.Null(error);
        Assert.Equal(expected, value);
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
        // Arrange
        using var document = JsonDocument.Parse(json);

        // Act
        var success = JsonValueConverter.TryConvert(document.RootElement, VirtualDataType.Text, out var value, out var error);

        // Assert
        Assert.True(success);
        Assert.Null(error);
        Assert.Equal(expected, value);
    }

    [Fact]
    public void WhenDurationIsANumber_ThenItIsInSeconds()
    {
        // Arrange
        using var document = JsonDocument.Parse("525580");

        // Act
        var success = JsonValueConverter.TryConvert(document.RootElement, VirtualDataType.Duration, out var value, out _);

        // Assert
        Assert.True(success);
        Assert.Equal(new TimeSpan(6, 1, 59, 40), value);
    }

    [Theory]
    [InlineData("1e30")]
    [InlineData("7e28")]
    [InlineData("922337203685.4776")]
    [InlineData("-922337203685.4776")]
    [InlineData("\"00:01:00\"")]
    public void WhenDurationDoesNotFit_ThenItIsAnError(string json)
    {
        // Act & Assert
        AssertError(json, VirtualDataType.Duration);
    }

    [Theory]
    [InlineData("\"2026-12-20T14:00:00Z\"")]
    [InlineData("\"2026-12-20T15:00:00+01:00\"")]
    public void WhenDateTimeHasAnOffset_ThenItIsTheInstant(string json)
    {
        // Arrange
        using var document = JsonDocument.Parse(json);

        // Act
        var success = JsonValueConverter.TryConvert(document.RootElement, VirtualDataType.DateTime, out var value, out _);

        // Assert
        Assert.True(success);
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 14, 0, 0, TimeSpan.Zero), value);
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
        // Arrange
        using var document = JsonDocument.Parse("null");

        // Act
        var success = JsonValueConverter.TryConvert(document.RootElement, dataType, out var value, out var error);

        // Assert
        Assert.True(success);
        Assert.Null(value);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("[1]", VirtualDataType.Number)]
    [InlineData("[]", VirtualDataType.Boolean)]
    [InlineData("[\"a\"]", VirtualDataType.Text)]
    [InlineData("[1]", VirtualDataType.Duration)]
    [InlineData("[]", VirtualDataType.DateTime)]
    public void WhenResultIsAnArray_ThenTheErrorSuggestsTheFirstItem(string json, VirtualDataType dataType)
    {
        // Act & Assert
        var error = AssertError(json, dataType);
        Assert.Contains("| [0]", error);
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
    [InlineData("922337203685.4775807", long.MaxValue)]
    [InlineData("-922337203685.4775808", long.MinValue)]
    public void WhenDurationIsAtTheLimit_ThenItIsAccepted(string json, long ticks)
    {
        // Arrange
        using var document = JsonDocument.Parse(json);

        // Act
        var success = JsonValueConverter.TryConvert(document.RootElement, VirtualDataType.Duration, out var value, out _);

        // Assert
        Assert.True(success);
        Assert.Equal(TimeSpan.FromTicks(ticks), value);
    }

    [Theory]
    [InlineData(VirtualDataType.Number)]
    [InlineData(VirtualDataType.Text)]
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
