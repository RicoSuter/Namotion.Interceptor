using System.Text.Json.Serialization;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests;

public class ParameterConverterTests
{
    [Theory]
    [InlineData(typeof(string))]
    [InlineData(typeof(int))]
    [InlineData(typeof(long))]
    [InlineData(typeof(double))]
    [InlineData(typeof(float))]
    [InlineData(typeof(decimal))]
    [InlineData(typeof(bool))]
    [InlineData(typeof(DateTime))]
    [InlineData(typeof(DateTimeOffset))]
    [InlineData(typeof(Guid))]
    [InlineData(typeof(TimeSpan))]
    public void IsSupported_ReturnsTrueForPrimitiveTypes(Type type)
    {
        // Act
        var result = ParameterConverter.IsSupported(type);

        // Assert
        Assert.True(result);
    }

    [Theory]
    [InlineData(typeof(int?))]
    [InlineData(typeof(bool?))]
    [InlineData(typeof(DateTime?))]
    [InlineData(typeof(Guid?))]
    public void IsSupported_ReturnsTrueForNullablePrimitives(Type type)
    {
        // Act
        var result = ParameterConverter.IsSupported(type);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void IsSupported_ReturnsTrueForEnums()
    {
        // Act
        var result = ParameterConverter.IsSupported(typeof(DayOfWeek));

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void IsSupported_ReturnsTrueForNullableEnums()
    {
        // Act
        var result = ParameterConverter.IsSupported(typeof(DayOfWeek?));

        // Assert
        Assert.True(result);
    }

    [Theory]
    [InlineData(typeof(object))]
    [InlineData(typeof(List<int>))]
    [InlineData(typeof(Dictionary<string, int>))]
    public void IsSupported_ReturnsFalseForComplexTypes(Type type)
    {
        // Act
        var result = ParameterConverter.IsSupported(type);

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void TryConvert_String_ReturnsInput()
    {
        // Act
        var success = ParameterConverter.TryConvert("hello", typeof(string), out var value);

        // Assert
        Assert.True(success);
        Assert.Equal("hello", value);
    }

    [Fact]
    public void TryConvert_EmptyStringToNullableString_ReturnsNull()
    {
        // Act
        var success = ParameterConverter.TryConvert("", typeof(string), out var value);

        // Assert
        Assert.True(success);
        Assert.Null(value);
    }

    [Theory]
    [InlineData("123", 123)]
    [InlineData("-456", -456)]
    [InlineData("0", 0)]
    public void TryConvert_Int_ParsesCorrectly(string input, int expected)
    {
        // Act
        var success = ParameterConverter.TryConvert(input, typeof(int), out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(expected, value);
    }

    [Fact]
    public void TryConvert_InvalidInt_ReturnsFalse()
    {
        // Act
        var success = ParameterConverter.TryConvert("abc", typeof(int), out var value);

        // Assert
        Assert.False(success);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData("True", true)]
    [InlineData("False", false)]
    public void TryConvert_Bool_ParsesCorrectly(string input, bool expected)
    {
        // Act
        var success = ParameterConverter.TryConvert(input, typeof(bool), out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(expected, value);
    }

    [Fact]
    public void TryConvert_Guid_ParsesCorrectly()
    {
        // Arrange
        var expected = Guid.NewGuid();

        // Act
        var success = ParameterConverter.TryConvert(expected.ToString(), typeof(Guid), out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(expected, value);
    }

    [Fact]
    public void TryConvert_TimeSpan_ParsesCorrectly()
    {
        // Act
        var success = ParameterConverter.TryConvert("01:30:00", typeof(TimeSpan), out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(TimeSpan.FromMinutes(90), value);
    }

    [Theory]
    [InlineData("60s", 60)]
    [InlineData("5m", 300)]
    [InlineData("1h30m", 5400)]
    [InlineData("00:05:00", 300)]
    [InlineData(" 1.02:00:00 ", 93600)]
    public void WhenDurationHasUnitsOrColons_ThenItConverts(string input, int expectedSeconds)
    {
        // Act
        var success = ParameterConverter.TryConvert(input, typeof(TimeSpan?), out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), value);
    }

    [Theory]
    [InlineData("60")]
    [InlineData("1.5")]
    public void WhenDurationHasNoUnit_ThenItIsRejectedWithAMessageAskingForAUnit(string input)
    {
        // Act
        var success = ParameterConverter.TryConvert(input, typeof(TimeSpan), out _);
        var message = ParameterConverter.GetInvalidInputMessage(input, typeof(TimeSpan));

        // Assert
        Assert.False(success);
        Assert.Equal("Add a unit, for example 60s", message);
    }

    [Fact]
    public void WhenDurationIsNotADuration_ThenItIsRejectedWithAMessageShowingExamples()
    {
        // Act
        var success = ParameterConverter.TryConvert("soon", typeof(TimeSpan), out _);
        var message = ParameterConverter.GetInvalidInputMessage("soon", typeof(TimeSpan));

        // Assert
        Assert.False(success);
        Assert.Equal("Invalid duration. For example 60s, 5m, 1h30m or 00:05:00", message);
    }

    [Theory]
    [InlineData(typeof(TimeSpan), "For example 60s, 5m, 1h30m or 00:05:00")]
    [InlineData(typeof(TimeSpan?), "For example 60s, 5m, 1h30m or 00:05:00")]
    [InlineData(typeof(int), null)]
    public void WhenInputHintIsRequested_ThenOnlyADurationHasOne(Type type, string? expected)
    {
        // Act
        var hint = ParameterConverter.GetInputHint(type);

        // Assert
        Assert.Equal(expected, hint);
    }

    [Fact]
    public void WhenInputIsInvalidForAnotherType_ThenTheMessageNamesTheType()
    {
        // Act
        var message = ParameterConverter.GetInvalidInputMessage("abc", typeof(int?));

        // Assert
        Assert.Equal("Invalid value for Int32", message);
    }

    [Fact]
    public void TryConvert_Enum_ParsesCorrectly()
    {
        // Act
        var success = ParameterConverter.TryConvert("Monday", typeof(DayOfWeek), out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(DayOfWeek.Monday, value);
    }

    [Fact]
    public void TryConvert_Enum_IgnoresCase()
    {
        // Act
        var success = ParameterConverter.TryConvert("monday", typeof(DayOfWeek), out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(DayOfWeek.Monday, value);
    }

    [Fact]
    public void TryConvert_NullableInt_ParsesCorrectly()
    {
        // Act
        var success = ParameterConverter.TryConvert("42", typeof(int?), out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(42, value);
    }

    [Fact]
    public void TryConvert_EmptyToNullableInt_ReturnsNull()
    {
        // Act
        var success = ParameterConverter.TryConvert("", typeof(int?), out var value);

        // Assert
        Assert.True(success);
        Assert.Null(value);
    }

    [Fact]
    public void TryConvert_EmptyToRequiredInt_ReturnsFalse()
    {
        // Act
        var success = ParameterConverter.TryConvert("", typeof(int), out var value);

        // Assert
        Assert.False(success);
    }

    [Theory]
    [InlineData("20", "0.2")]
    [InlineData("100", "1")]
    [InlineData("12.5", "0.125")]
    [InlineData("-100", "-1")]
    [InlineData("0", "0")]
    public void WhenPercentDecimalIsEntered_ThenTheFractionIsReturned(string input, string expected)
    {
        // Act
        var success = ParameterConverter.TryConvert(input, typeof(decimal), StateUnit.Percent, out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), value);
    }

    [Fact]
    public void WhenPercentDoubleIsEntered_ThenTheFractionIsReturned()
    {
        // Act
        var success = ParameterConverter.TryConvert("33.3", typeof(double), StateUnit.Percent, out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(0.333, value);
    }

    [Fact]
    public void WhenPercentNullableDecimalIsEntered_ThenTheFractionIsReturned()
    {
        // Act
        var success = ParameterConverter.TryConvert("50", typeof(decimal?), StateUnit.Percent, out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(0.5m, value);
    }

    [Fact]
    public void WhenPercentNullableDecimalIsEmpty_ThenNullIsReturned()
    {
        // Act
        var success = ParameterConverter.TryConvert("", typeof(decimal?), StateUnit.Percent, out var value);

        // Assert
        Assert.True(success);
        Assert.Null(value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(StateUnit.Default)]
    [InlineData(StateUnit.DegreeCelsius)]
    public void WhenUnitIsNotPercent_ThenTheValueIsUnchanged(StateUnit? unit)
    {
        // Act
        var success = ParameterConverter.TryConvert("20", typeof(decimal), unit, out var value);

        // Assert
        Assert.True(success);
        Assert.Equal(20m, value);
    }

    [Fact]
    public void WhenPercentInputIsInvalid_ThenConversionFails()
    {
        // Act
        var success = ParameterConverter.TryConvert("abc", typeof(decimal), StateUnit.Percent, out _);

        // Assert
        Assert.False(success);
    }

    [Theory]
    [InlineData(typeof(TestMessage), true, true)]
    [InlineData(typeof(TestEnvelope), false, true)]
    [InlineData(typeof(TestCollidingMessage), false, true)]
    [InlineData(typeof(List<int>), false, true)]
    [InlineData(typeof(int[]), false, true)]
    [InlineData(typeof(string), false, false)]
    [InlineData(typeof(int), false, false)]
    [InlineData(typeof(object), false, false)]
    [InlineData(typeof(IDisposable), false, false)]
    [InlineData(typeof(Action), false, false)]
    [InlineData(typeof(TestInterceptorSubject), false, false)]
    public void WhenTypeIsClassified_ThenItIsASupportedObjectOrAJsonObjectAsExpected(Type type, bool expectedSupportedObject, bool expectedJsonObject)
    {
        // Act
        var isSupportedObject = ParameterConverter.IsSupportedObject(type);
        var isJsonObject = ParameterConverter.IsJsonObject(type);

        // Assert
        Assert.Equal(expectedSupportedObject, isSupportedObject);
        Assert.Equal(expectedJsonObject, isJsonObject);
    }

    [Fact]
    public void WhenTypeIsByRefPointerByRefLikeOrOpenGeneric_ThenItIsNotEnterable()
    {
        // Arrange
        Type[] types =
        [
            typeof(int).MakeByRefType(),
            typeof(int).MakePointerType(),
            typeof(Span<int>),
            typeof(List<>),
            typeof(List<>).GetGenericArguments()[0]
        ];

        // Act & Assert
        Assert.All(types, type =>
        {
            Assert.False(ParameterConverter.IsSupported(type));
            Assert.False(ParameterConverter.IsSupportedObject(type));
            Assert.False(ParameterConverter.IsJsonObject(type));
            Assert.Empty(ParameterConverter.GetObjectMembers(type));
        });
    }

    [Fact]
    public void WhenGettingObjectMembers_ThenRequiredIsDescribed()
    {
        // Act
        var members = ParameterConverter.GetObjectMembers(typeof(TestMessage));

        // Assert
        Assert.Equal(["Text", "Title", "Level", "Count"], members.Select(member => member.Name));
        Assert.True(members[0].IsRequired);
        Assert.False(members[2].IsRequired);
    }

    [Theory]
    [InlineData(null, TestLevel.Normal)]
    [InlineData("High", TestLevel.High)]
    public void WhenCreatingObjectFromInputs_ThenMembersAreConvertedAndDefaultsKept(string? levelInput, TestLevel expectedLevel)
    {
        // Arrange
        var inputs = new Dictionary<string, string?> { ["Text"] = "Hello", ["Level"] = levelInput, ["Count"] = "3" };

        // Act
        var success = ParameterConverter.TryCreateObject(typeof(TestMessage), inputs, out var value, out var error);

        // Assert
        Assert.True(success, error);
        var message = Assert.IsType<TestMessage>(value);
        Assert.Equal("Hello", message.Text);
        Assert.Null(message.Title);
        Assert.Equal(expectedLevel, message.Level);
        Assert.Equal(3, message.Count);
    }

    [Fact]
    public void WhenAnObjectIsCreatedFromValues_ThenTheValuesAreTakenAsTheyAre()
    {
        // Arrange
        var values = new Dictionary<string, object?> { ["Text"] = string.Empty, ["Level"] = TestLevel.High, ["Count"] = 3 };

        // Act
        var success = ParameterConverter.TryCreateObject(typeof(TestMessage), values, out var value, out var error);

        // Assert
        Assert.True(success, error);
        Assert.Equal(new TestMessage { Text = string.Empty, Level = TestLevel.High, Count = 3 }, value);
    }

    [Fact]
    public void WhenAnObjectIsCreatedFromValuesWithoutARequiredMember_ThenCreatingFails()
    {
        // Act
        var success = ParameterConverter.TryCreateObject(typeof(TestMessage), new Dictionary<string, object?> { ["Title"] = "Hi" }, out var value, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(value);
        Assert.Equal("Text is required", error);
    }

    [Fact]
    public void WhenRequiredMemberHasNoInput_ThenCreatingFails()
    {
        // Act
        var success = ParameterConverter.TryCreateObject(typeof(TestMessage), new Dictionary<string, string?>(), out var value, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(value);
        Assert.Equal("Text is required", error);
    }

    [Fact]
    public void WhenBoolMemberHasNoInput_ThenItKeepsItsDefault()
    {
        // Act
        var success = ParameterConverter.TryCreateObject(typeof(TestSoundMessage), new Dictionary<string, string?>(), out var value, out var error);

        // Assert
        Assert.True(success, error);
        Assert.True(Assert.IsType<TestSoundMessage>(value).Sound);
    }

    [Fact]
    public void WhenRecordIsPositional_ThenConstructorParametersWithoutDefaultAreRequired()
    {
        // Act
        var members = ParameterConverter.GetObjectMembers(typeof(TestCommand));

        // Assert
        Assert.Equal(["Target", "Level", "Mode"], members.Select(member => member.Name));
        Assert.Equal([true, true, false], members.Select(member => member.IsRequired));
    }

    [Fact]
    public void WhenPositionalRecordHasNoInputs_ThenCreatingFails()
    {
        // Act
        var success = ParameterConverter.TryCreateObject(typeof(TestCommand), new Dictionary<string, string?>(), out var value, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(value);
        Assert.Equal("Target is required", error);
    }

    [Fact]
    public void WhenPositionalRecordParameterWithDefaultHasNoInput_ThenItKeepsItsDefault()
    {
        // Arrange
        var inputs = new Dictionary<string, string?> { ["Target"] = "Lamp", ["Level"] = "2" };

        // Act
        var success = ParameterConverter.TryCreateObject(typeof(TestCommand), inputs, out var value, out var error);

        // Assert
        Assert.True(success, error);
        Assert.Equal(new TestCommand("Lamp", 2), value);
    }

    [Fact]
    public void WhenMemberIsSetOnlyThroughTheConstructor_ThenItIsListedAndBound()
    {
        // Arrange
        var inputs = new Dictionary<string, string?> { ["A"] = "Hello" };

        // Act
        var members = ParameterConverter.GetObjectMembers(typeof(TestConstructorMessage));
        var success = ParameterConverter.TryCreateObject(typeof(TestConstructorMessage), inputs, out var value, out var error);

        // Assert
        Assert.Equal(["A"], members.Select(member => member.Name));
        Assert.True(success, error);
        Assert.Equal("Hello", Assert.IsType<TestConstructorMessage>(value).A);
    }

    [Fact]
    public void WhenMemberInputIsInvalid_ThenCreatingFails()
    {
        // Arrange
        var inputs = new Dictionary<string, string?> { ["Text"] = "Hello", ["Count"] = "many" };

        // Act
        var success = ParameterConverter.TryCreateObject(typeof(TestMessage), inputs, out _, out var error);

        // Assert
        Assert.False(success);
        Assert.Equal("Invalid value for Count", error);
    }

    [Fact]
    public void WhenParsingValidJson_ThenObjectIsCreatedWithAnyNameCase()
    {
        // Act
        var success = ParameterConverter.TryParseJson("""{"text":"Hi","inner":{"value":2}}""", typeof(TestEnvelope), isNullable: false, out var value, out var error);

        // Assert
        Assert.True(success, error);
        var envelope = Assert.IsType<TestEnvelope>(value);
        Assert.Equal("Hi", envelope.Text);
        Assert.Equal(2, envelope.Inner!.Value);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("""{"text":"Hi","sound":"siren"}""")]
    [InlineData("""{"text":"Hi","level":1}""")]
    public void WhenParsingInvalidJson_ThenErrorIsReturned(string json)
    {
        // Act
        var success = ParameterConverter.TryParseJson(json, typeof(TestMessage), isNullable: false, out var value, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(value);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Theory]
    [InlineData("  ", false, false)]
    [InlineData("  ", true, true)]
    [InlineData("null", false, false)]
    [InlineData("null", true, true)]
    public void WhenJsonIsBlankOrNull_ThenOnlyANullableParameterAcceptsIt(string json, bool isNullable, bool expectedSuccess)
    {
        // Act
        var success = ParameterConverter.TryParseJson(json, typeof(TestEnvelope), isNullable, out var value, out var error);

        // Assert
        Assert.Equal(expectedSuccess, success);
        Assert.Null(value);
        Assert.Equal(expectedSuccess ? null : "This field is required", error);
    }

    [Fact]
    public void WhenMemberHasJsonPropertyName_ThenInputBindsByJsonName()
    {
        // Arrange
        var inputs = new Dictionary<string, string?> { ["display_name"] = "Hello" };

        // Act
        var success = ParameterConverter.TryCreateObject(typeof(TestRenamedMessage), inputs, out var value, out var error);

        // Assert
        Assert.True(success, error);
        Assert.Equal("Hello", Assert.IsType<TestRenamedMessage>(value).DisplayName);
    }

    [Fact]
    public void WhenCreatingObjectWithNaNInput_ThenDoubleMemberIsSetToNaN()
    {
        // Arrange
        var inputs = new Dictionary<string, string?> { ["Value"] = "NaN" };

        // Act
        var success = ParameterConverter.TryCreateObject(typeof(TestDoubleMessage), inputs, out var value, out var error);

        // Assert
        Assert.True(success, error);
        Assert.True(double.IsNaN(Assert.IsType<TestDoubleMessage>(value).Value));
    }

    [Fact]
    public void WhenSetterThrowsArgumentException_ThenParsingFailsWithExceptionMessage()
    {
        // Act
        var success = ParameterConverter.TryParseJson("""{"text":""}""", typeof(TestThrowingMessage), isNullable: false, out var value, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(value);
        Assert.Equal("Text must not be empty", error);
    }

    [Fact]
    public void WhenMemberNamesCollide_ThenParsingFailsWithExceptionMessage()
    {
        // Act
        var success = ParameterConverter.TryParseJson("{}", typeof(TestCollidingMessage), isNullable: false, out var value, out var error);

        // Assert
        Assert.False(success);
        Assert.Null(value);
        Assert.False(string.IsNullOrEmpty(error));
    }

    public sealed record TestMessage
    {
        public required string Text { get; init; }

        public string? Title { get; init; }

        public TestLevel Level { get; init; } = TestLevel.Normal;

        public int? Count { get; init; }
    }

    public sealed record TestSoundMessage
    {
        public bool Sound { get; init; } = true;
    }

    public sealed record TestCommand(string Target, int Level, string Mode = "Auto");

    public sealed class TestConstructorMessage
    {
        public TestConstructorMessage(string a)
        {
            A = a;
        }

        public string A { get; }
    }

    public enum TestLevel
    {
        Normal,
        High
    }

    public sealed class TestEnvelope
    {
        public string? Text { get; set; }

        public TestInner? Inner { get; set; }
    }

    public sealed class TestInner
    {
        public int Value { get; set; }
    }

    public sealed class TestRenamedMessage
    {
        [JsonPropertyName("display_name")]
        public string DisplayName { get; set; } = string.Empty;
    }

    public sealed class TestDoubleMessage
    {
        public double Value { get; set; }
    }

    public sealed class TestCollidingMessage
    {
        [JsonPropertyName("text")]
        public string? First { get; set; }

        [JsonPropertyName("text")]
        public string? Second { get; set; }
    }

    public sealed class TestThrowingMessage
    {
        private string _text = string.Empty;

        public string Text
        {
            get => _text;
            set => _text = value.Length > 0 ? value : throw new ArgumentException("Text must not be empty");
        }
    }
}

[InterceptorSubject]
public partial class TestInterceptorSubject
{
}
