using Namotion.Devices.Nut.Protocol;

namespace Namotion.Devices.Nut.Tests.Protocol;

public class NutLineParserTests
{
    [Fact]
    public void WhenLineHasQuotedValueWithSpaces_ThenItIsOneToken()
    {
        // Act
        var tokens = NutLineParser.Split("UPS cyberpower \"CP1600 rack\"");

        // Assert
        Assert.Equal(["UPS", "cyberpower", "CP1600 rack"], tokens);
    }

    [Fact]
    public void WhenQuotedValueHasEscapes_ThenTheyAreUnescaped()
    {
        // Act
        var tokens = NutLineParser.Split("VAR ups ups.mfr \"a \\\"b\\\" c\\\\d\"");

        // Assert
        Assert.Equal("a \"b\" c\\d", tokens[3]);
    }

    [Fact]
    public void WhenQuoteIsUnterminated_ThenProtocolExceptionIsThrown()
    {
        // Act & Assert
        Assert.Throws<NutProtocolException>(() => NutLineParser.Split("UPS ups \"unterminated"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a b")]
    [InlineData("a\"b")]
    [InlineData("a\\b")]
    public void WhenQuotingAValue_ThenSplitReturnsItUnchanged(string value)
    {
        // Act
        var tokens = NutLineParser.Split(NutLineParser.Quote(value));

        // Assert
        Assert.Equal([value], tokens);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r")]
    [InlineData("\0")]
    [InlineData("x\nINSTCMD ups beeper.off")]
    public void WhenQuotingAValueWithControlCharacters_ThenArgumentExceptionIsThrown(string value)
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() => NutLineParser.Quote(value));
    }

    [Theory]
    [InlineData("VAR ups ups.alarm \"a\tb\rc\u0000d\u007fe\u0085f\"", "a b c d e f")]
    [InlineData("VAR ups ups.alarm \"\u001b[31mred\"", " [31mred")]
    public void WhenQuotedValueHasControlCharacters_ThenTheyAreReplacedWithSpaces(string line, string expected)
    {
        // Act
        var tokens = NutLineParser.Split(line);

        // Assert
        Assert.Equal(["VAR", "ups", "ups.alarm", expected], tokens);
    }

    [Fact]
    public void WhenUnquotedTokenHasControlCharacter_ThenItSeparatesTokens()
    {
        // Act
        var tokens = NutLineParser.Split("ERR\tACCESS-DENIED");

        // Assert
        Assert.Equal(["ERR", "ACCESS-DENIED"], tokens);
    }

    [Fact]
    public void WhenTextIsWithinTheLimit_ThenTruncateReturnsTheSameInstance()
    {
        // Arrange
        var value = new string('x', NutLineParser.MaxTextLength);

        // Act
        var result = NutLineParser.Truncate(value);

        // Assert
        Assert.Same(value, result);
    }

    [Fact]
    public void WhenTextExceedsTheLimit_ThenTruncateCutsItToTheLimit()
    {
        // Act
        var result = NutLineParser.Truncate(new string('x', NutLineParser.MaxTextLength + 1));

        // Assert
        Assert.Equal(new string('x', NutLineParser.MaxTextLength), result);
    }

    [Fact]
    public void WhenTheLimitFallsInsideASurrogatePair_ThenTruncateKeepsThePairWhole()
    {
        // Arrange
        var value = new string('x', NutLineParser.MaxTextLength - 1) + "\U0001F50B" + "x";

        // Act
        var result = NutLineParser.Truncate(value);

        // Assert
        Assert.Equal(new string('x', NutLineParser.MaxTextLength - 1), result);
    }
}
