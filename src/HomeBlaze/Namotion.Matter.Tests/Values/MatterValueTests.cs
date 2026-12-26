using System.Globalization;
using Namotion.Matter.Values;
using static Namotion.Matter.Tests.MatterJson;

namespace Namotion.Matter.Tests.Values;

public class MatterValueTests
{
    [Theory]
    [InlineData("null", MatterValueKind.Null)]
    [InlineData("true", MatterValueKind.Boolean)]
    [InlineData("1.5", MatterValueKind.Number)]
    [InlineData("\"text\"", MatterValueKind.String)]
    [InlineData("[1,2]", MatterValueKind.List)]
    [InlineData("{\"0\":1}", MatterValueKind.Struct)]
    public void WhenCreatedFromJson_ThenKindMatches(string json, MatterValueKind expected)
    {
        // Act
        var value = Parse(json);

        // Assert
        Assert.Equal(expected, value.Kind);
    }

    [Fact]
    public void WhenDefault_ThenValueIsNull()
    {
        // Act
        var value = default(MatterValue);

        // Assert
        Assert.True(value.IsNull);
        Assert.Equal("null", value.ToString());
    }

    [Fact]
    public void WhenNumberIsUInt64Maximum_ThenItIsReadExactly()
    {
        // Act
        var value = Parse("18446744073709551615");

        // Assert
        Assert.Equal(ulong.MaxValue, value.GetUInt64());
    }

    [Fact]
    public void WhenStructIsKeyedByTag_ThenFieldIsFoundByTag()
    {
        // Arrange
        var value = Parse("{\"0\":22,\"1\":4}");

        // Act
        var found = value.TryGetField(1, "revision", out var field);

        // Assert
        Assert.True(found);
        Assert.Equal(4, field.GetInt64());
    }

    [Fact]
    public void WhenStructIsKeyedByName_ThenFieldIsFoundByName()
    {
        // Arrange
        var value = Parse("{\"newPosition\":1}");

        // Act
        var found = value.TryGetField(0, "newPosition", out var field);

        // Assert
        Assert.True(found);
        Assert.Equal(1, field.GetInt64());
    }

    [Fact]
    public void WhenFieldIsMissing_ThenTryGetFieldFails()
    {
        // Arrange
        var value = Parse("{\"0\":1}");

        // Act
        var found = value.TryGetField(5, "other", out var field);

        // Assert
        Assert.False(found);
        Assert.True(field.IsNull);
    }

    [Fact]
    public void WhenValueIsNotStruct_ThenTryGetFieldFails()
    {
        // Act
        var found = Parse("[1]").TryGetField(0, "first", out _);

        // Assert
        Assert.False(found);
    }

    [Fact]
    public void WhenOctetStringIsBase64_ThenBytesAreDecoded()
    {
        // Act
        var bytes = Parse("\"AQID\"").GetBytes();

        // Assert
        Assert.Equal([1, 2, 3], bytes);
    }

    [Fact]
    public void WhenReadingWrongKind_ThenInvalidOperationExceptionIsThrown()
    {
        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => Parse("\"text\"").GetBoolean());
    }

    [Theory]
    [InlineData("1", "1.0")]
    [InlineData("{\"0\":1,\"1\":[true,\"a\"]}", "{\"1\":[true,\"a\"],\"0\":1}")]
    [InlineData("\"A\"", "\"\\u0041\"")]
    [InlineData("null", "null")]
    public void WhenContentIsEqual_ThenValuesAreEqual(string json, string otherJson)
    {
        // Act
        var value = Parse(json);
        var other = Parse(otherJson);

        // Assert
        Assert.True(value == other);
        Assert.False(value != other);
        Assert.True(value.Equals((object)other));
        Assert.Equal(value.GetHashCode(), other.GetHashCode());
    }

    [Theory]
    [InlineData("1", "2")]
    [InlineData("[1,2]", "[2,1]")]
    [InlineData("{\"0\":1}", "{\"0\":1,\"1\":2}")]
    [InlineData("null", "false")]
    [InlineData("\"1\"", "1")]
    public void WhenContentDiffers_ThenValuesAreNotEqual(string json, string otherJson)
    {
        // Act
        var value = Parse(json);
        var other = Parse(otherJson);

        // Assert
        Assert.False(value == other);
        Assert.True(value != other);
    }

    [Fact]
    public void WhenDefaultIsComparedToJsonNull_ThenTheyAreEqual()
    {
        // Act & Assert
        Assert.Equal(default, Parse("null"));
        Assert.NotEqual(default, Parse("0"));
    }

    [Fact]
    public void WhenReadingSizedIntegers_ThenValuesAreConverted()
    {
        // Act
        var value = Parse("200");

        // Assert
        Assert.Equal((byte)200, value.GetByte());
        Assert.Equal((ushort)200, value.GetUInt16());
        Assert.Equal(200u, value.GetUInt32());
        Assert.Equal((short)200, value.GetInt16());
        Assert.Equal(200, value.GetInt32());
        Assert.Equal(200f, value.GetSingle());
    }

    [Fact]
    public void WhenNumberDoesNotFitSizedInteger_ThenGetterThrowsFormatException()
    {
        // Act & Assert
        Assert.Throws<FormatException>(() => Parse("300").GetByte());
        Assert.Throws<FormatException>(() => Parse("200").GetSByte());
    }

    [Theory]
    [InlineData("0", "2000-01-01T00:00:00Z")]
    [InlineData("849182400", "2026-11-28T12:00:00Z")]
    [InlineData("-946684800", "1970-01-01T00:00:00Z")]
    public void WhenReadingEpochSeconds_ThenTheyCountFromTheMatterEpoch(string json, string expected)
    {
        // Act
        var time = Parse(json).GetEpochSeconds();

        // Assert
        Assert.Equal(DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture), time);
    }

    [Theory]
    [InlineData("0", "2000-01-01T00:00:00Z")]
    [InlineData("849182400000001", "2026-11-28T12:00:00.000001Z")]
    public void WhenReadingEpochMicroseconds_ThenTheyCountFromTheMatterEpoch(string json, string expected)
    {
        // Act
        var time = Parse(json).GetEpochMicroseconds();

        // Assert
        Assert.Equal(DateTimeOffset.Parse(expected, CultureInfo.InvariantCulture), time);
    }

    [Fact]
    public void WhenReadingPosixMilliseconds_ThenTheyCountFromTheUnixEpoch()
    {
        // Act
        var time = Parse("1795867200001").GetPosixMilliseconds();

        // Assert
        Assert.Equal(new DateTimeOffset(2026, 11, 28, 12, 0, 0, 1, TimeSpan.Zero), time);
    }

    [Fact]
    public void WhenReadingElapsedSeconds_ThenDurationIsReturned()
    {
        // Act
        var duration = Parse("3600").GetElapsedSeconds();

        // Assert
        Assert.Equal(TimeSpan.FromHours(1), duration);
        Assert.Throws<FormatException>(() => Parse("-1").GetElapsedSeconds());
    }

    [Fact]
    public void WhenReadingLocalEpochTime_ThenWallClockTimeOfUnspecifiedKindIsReturned()
    {
        // Act
        var seconds = Parse("849182400").GetLocalEpochSeconds();
        var microseconds = Parse("849182400000001").GetLocalEpochMicroseconds();

        // Assert
        Assert.Equal((new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Unspecified), DateTimeKind.Unspecified), (seconds, seconds.Kind));
        Assert.Equal((new DateTime(2026, 11, 28, 12, 0, 0, DateTimeKind.Unspecified).AddTicks(10), DateTimeKind.Unspecified), (microseconds, microseconds.Kind));
    }

    [Fact]
    public void WhenTimeIsOutsideDateTimeOffset_ThenGetterThrowsFormatException()
    {
        // Act & Assert
        Assert.Throws<FormatException>(() => Parse("9223372036854775807").GetEpochSeconds());
        Assert.Throws<FormatException>(() => Parse("9223372036854775807").GetEpochMicroseconds());
        Assert.Throws<FormatException>(() => Parse("9223372036854775807").GetPosixMilliseconds());
    }

    [Fact]
    public void WhenReadingList_ThenEachItemIsRead()
    {
        // Act
        var items = Parse("[1,2,3]").GetList(static item => item.GetByte());
        var empty = Parse("[]").GetList(static item => item.GetByte());

        // Assert
        Assert.Equal([(byte)1, 2, 3], items);
        Assert.Empty(empty);
    }
}
