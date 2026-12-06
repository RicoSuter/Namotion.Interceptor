using Namotion.Interceptor.Registry.Paths;

namespace Namotion.Interceptor.Registry.Tests.Paths;

public class InlineKeySpellingTests
{
    [Theory]
    [InlineData("Kitchen", "Children", true)]
    [InlineData("Living Room", "Children", true)]
    [InlineData("x]y", "Children", true)]
    [InlineData("a'b", "Children", true)]
    [InlineData("", "Children", false)]
    [InlineData("a.b", "Children", false)]
    [InlineData("a[b", "Children", false)]
    [InlineData("Children", "Children", false)]
    public void WhenTheTextOfAnInlineKeyIsChecked_ThenOnlyOneNonEmptyNameOtherThanTheOwnSegmentHasTheBareSpelling(string keyText, string ownSegment, bool expected)
    {
        // Arrange
        var pathProvider = DefaultPathProvider.Instance;

        // Act
        var result = pathProvider.IsBareInlineKeySpelling(keyText, ownSegment);

        // Assert
        Assert.Equal(expected, result);
    }

    [Fact]
    public void WhenAPropertyIsTheInlinePathsPropertyOfItsType_ThenItReportsIt()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithRegistry();
        var container = new TestInlineContainer(context);
        var registered = container.TryGetRegisteredSubject()!;

        // Act
        var children = registered.TryGetProperty(nameof(TestInlineContainer.Children))!.IsInlinePathsProperty;
        var name = registered.TryGetProperty(nameof(TestInlineContainer.Name))!.IsInlinePathsProperty;

        // Assert
        Assert.True(children);
        Assert.False(name);
    }

    [Fact]
    public void WhenAPlainPropertyIsChecked_ThenItsEffectivelyIncludedSegmentIsItsName()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create().WithRegistry();
        var container = new TestInlineContainer(context);
        var registered = container.TryGetRegisteredSubject()!;
        var name = registered.TryGetProperty(nameof(TestInlineContainer.Name))!;
        var pathProvider = DefaultPathProvider.Instance;

        // Act
        var isIncluded = pathProvider.TryGetEffectivelyIncludedSegment(name, out var segment);

        // Assert
        Assert.True(isIncluded);
        Assert.Equal(nameof(TestInlineContainer.Name), segment);
    }
}
