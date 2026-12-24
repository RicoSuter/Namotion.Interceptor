using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Blazor.Texts;

namespace HomeBlaze.Energy.Blazor.Tests.Texts;

public class ReasonTextTests
{
    public static TheoryData<LoadReasonKind> Kinds => [.. Enum.GetValues<LoadReasonKind>()];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void WhenAReasonIsDescribed_ThenItIsASentenceWithoutAPlaceholder(LoadReasonKind kind)
    {
        // Act
        string[] sentences =
        [
            ReasonText.Describe(kind, "14:35", hasBattery: true),
            ReasonText.Describe(kind, until: null, hasBattery: false),
            ReasonText.DescribePast(kind, "14:35", hasBattery: true),
            ReasonText.DescribePast(kind, until: null, hasBattery: false),
            ReasonText.DescribeLasting(kind, hasBattery: false)
        ];

        // Assert
        Assert.All(sentences, sentence =>
        {
            Assert.EndsWith(".", sentence, StringComparison.Ordinal);
            Assert.DoesNotContain("{", sentence, StringComparison.Ordinal);
            Assert.DoesNotContain(kind.ToString(), sentence, StringComparison.Ordinal);
            Assert.DoesNotContain("  ", sentence, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void WhenAllReasonsAreDescribed_ThenNoTwoAreTheSame()
    {
        // Act
        var sentences = Enum.GetValues<LoadReasonKind>().Select(kind => ReasonText.Describe(kind, "14:35", hasBattery: true)).ToArray();

        // Assert
        Assert.Equal(sentences.Length, sentences.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData(LoadReasonKind.StartingSoon)]
    [InlineData(LoadReasonKind.StoppingSoon)]
    [InlineData(LoadReasonKind.KeptRunning)]
    [InlineData(LoadReasonKind.WaitingAfterStop)]
    public void WhenTheReasonHasAnEnd_ThenTheSentenceNamesIt(LoadReasonKind kind)
    {
        // Act
        string[] sentences = [ReasonText.Describe(kind, "14:35", hasBattery: true), ReasonText.DescribePast(kind, "14:35", hasBattery: true)];

        // Assert
        Assert.All(sentences, sentence => Assert.Contains("14:35", sentence, StringComparison.Ordinal));
        Assert.DoesNotContain("soon", ReasonText.DescribeLasting(kind, hasBattery: true), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "The spare solar power is not enough alone, the house battery or the grid would add the rest that you allow.")]
    [InlineData(false, "The spare solar power is not enough alone, the grid would add the rest that you allow.")]
    public void WhenTheAllowanceIsUsed_ThenTheHouseBatteryIsOnlyNamedWhenThereIsOne(bool hasBattery, string expected)
    {
        // Act & Assert
        Assert.Equal(expected, ReasonText.Describe(LoadReasonKind.OnGridAllowance, until: null, hasBattery));
    }

    [Fact]
    public void WhenTheKindIsUnknown_ThenItThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => ReasonText.Describe((LoadReasonKind)999, until: null, hasBattery: true));
    }
}
