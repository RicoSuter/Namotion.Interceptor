using Namotion.Matter.Generator;

namespace Namotion.Matter.Tests.Generator;

public class MatterNamesTests
{
    [Theory]
    [InlineData("MoveToLevelWithOnOff", "moveToLevelWithOnOff")]
    [InlineData("semtag", "semtag")]
    [InlineData("2G4", "2G4")]
    public void WhenGettingDefaultPropertyName_ThenFirstLetterIsLowerCase(string name, string expected)
    {
        // Act
        var propertyName = MatterNames.ToPropertyName(name);

        // Assert
        Assert.Equal(expected, propertyName);
    }

    [Theory]
    [InlineData("onOff", "OnOff")]
    [InlineData("icdManagement", "IcdManagement")]
    [InlineData("errorStateId", "ErrorStateId")]
    [InlineData("12Hr", "_12Hr")]
    [InlineData("2G4", "_2G4")]
    public void WhenConvertingToIdentifier_ThenPascalCaseIdentifierIsReturned(string propertyName, string expected)
    {
        // Act
        var identifier = MatterNames.ToIdentifier(propertyName);

        // Assert
        Assert.Equal(expected, identifier);
    }

    [Fact]
    public void WhenNameIsNotAnIdentifier_ThenConvertingToIdentifierThrows()
    {
        // Act & Assert
        Assert.Throws<InvalidDataException>(() => MatterNames.ToIdentifier("on/off"));
    }
}
