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
}
