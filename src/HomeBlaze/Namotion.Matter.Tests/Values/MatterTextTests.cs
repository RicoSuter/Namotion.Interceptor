using System.Globalization;
using System.Text;
using Namotion.Matter.Clusters;
using Namotion.Matter.Values;

namespace Namotion.Matter.Tests.Values;

public class MatterTextTests
{
    [Fact]
    public void WhenAppendingSeveralFields_ThenTheyAreSeparatedByComma()
    {
        // Arrange
        var text = new StringBuilder("{");

        // Act
        MatterText.AppendField(text, "First", 1);
        MatterText.AppendField(text, "Second", null);

        // Assert
        Assert.Equal("{First: 1, Second: null", text.ToString());
    }

    [Fact]
    public void WhenValueIsString_ThenItIsQuotedAndDistinctFromNull()
    {
        // Arrange
        var text = new StringBuilder("{");

        // Act
        MatterText.AppendField(text, "Empty", "");
        MatterText.AppendField(text, "Word", "null");
        MatterText.AppendField(text, "Missing", null);
        MatterText.AppendField(text, "Escaped", "a\"b\\c");

        // Assert
        Assert.Equal("{Empty: \"\", Word: \"null\", Missing: null, Escaped: \"a\\\"b\\\\c\"", text.ToString());
    }

    [Fact]
    public void WhenValueIsBytes_ThenOnlyItsLengthShows()
    {
        // Act
        var text = Format(new byte[] { 0x0A, 0xFF, 0x00 });

        // Assert
        Assert.Equal("{Value: [3 bytes]", text);
    }

    [Fact]
    public void WhenValueIsTimePoint_ThenItShowsAsIso8601Utc()
    {
        // Act
        var text = Format(new DateTimeOffset(2026, 12, 26, 14, 30, 5, 250, TimeSpan.FromHours(2)));

        // Assert
        Assert.Equal("{Value: 2026-12-26T12:30:05.25Z", text);
    }

    [Fact]
    public void WhenValueIsLocalTime_ThenItShowsWithoutZone()
    {
        // Act
        var text = Format(new DateTime(2026, 12, 26, 7, 0, 0, DateTimeKind.Unspecified));

        // Assert
        Assert.Equal("{Value: 2026-12-26T07:00:00", text);
    }

    [Fact]
    public void WhenValueIsDuration_ThenItShowsInConstantFormat()
    {
        // Act
        var text = Format(new TimeSpan(1, 2, 3, 4));

        // Assert
        Assert.Equal("{Value: 1.02:03:04", text);
    }

    [Fact]
    public void WhenValueIsListOfEnums_ThenEachShowsItsName()
    {
        // Act
        var text = Format(new[] { DishwasherMode.ModeTag.Quick, DishwasherMode.ModeTag.Quiet });

        // Assert
        Assert.Equal("{Value: [Quick, Quiet]", text);
    }

    [Fact]
    public void WhenCultureUsesDecimalComma_ThenTheTextStaysCultureInvariant()
    {
        // Arrange
        var previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var text = new StringBuilder("{");

            // Act
            MatterText.AppendField(text, "Level", -1.5);
            MatterText.AppendField(text, "Time", new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero));
            MatterText.AppendField(text, "Values", new[] { 0.25, 1000.5 });

            // Assert
            Assert.Equal("{Level: -1.5, Time: 2026-12-26T12:00:00Z, Values: [0.25, 1000.5]", text.ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    private static string Format(object value)
    {
        var text = new StringBuilder("{");
        MatterText.AppendField(text, "Value", value);
        return text.ToString();
    }
}
