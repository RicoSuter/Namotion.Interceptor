using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class NameRulesTests
{
    private const string InvalidRoleNameError =
        "The role name is not valid. Use lowercase letters a-z, digits, '.', '-' or '_', starting with a letter or digit, at most 64 characters.";

    [Theory]
    [InlineData("a")]
    [InlineData("7")]
    [InlineData("family")]
    [InlineData("kitchen.lights")]
    [InlineData("kids-room_2")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123")]
    public void WhenANameFollowsTheRule_ThenNoErrorIsReturned(string name)
    {
        // Act
        var error = NameRules.GetNameError(name, "role name");

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData("Family")]
    [InlineData("FAMILY")]
    [InlineData("family room")]
    [InlineData(" family")]
    [InlineData("family ")]
    [InlineData(".family")]
    [InlineData("-family")]
    [InlineData("_family")]
    [InlineData("café")]
    [InlineData("fam​ily")]
    [InlineData("fam‮ily")]
    [InlineData("fam/ily")]
    [InlineData("fam[0]")]
    [InlineData("ｆamily")]
    [InlineData("01234567890123456789012345678901234567890123456789012345678901234")]
    public void WhenANameBreaksTheRule_ThenItIsRefusedWithTheRule(string name)
    {
        // Act
        var error = NameRules.GetNameError(name, "role name");

        // Assert
        Assert.Equal(InvalidRoleNameError, error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void WhenANameIsMissing_ThenItIsRequired(string? name)
    {
        // Act
        var error = NameRules.GetNameError(name, "user name");

        // Assert
        Assert.Equal("A user name is required.", error);
    }

    [Fact]
    public void WhenARoleNameBreaksTheRule_ThenTheRoleNameErrorNamesTheRule()
    {
        // Act
        var error = AuthorizationService.GetRoleNameError("Family");

        // Assert
        Assert.Equal(InvalidRoleNameError, error);
    }

    [Fact]
    public void WhenTheBuiltInNamesAreChecked_ThenEachFollowsTheRule()
    {
        // Arrange
        string[] names = [BuiltInUsers.AnonymousName, BuiltInUsers.McpName, BuiltInRoles.ReaderName, BuiltInRoles.OperatorName];

        // Act & Assert
        Assert.Equal(["anonymous", "mcp", "reader", "operator"], names);
        Assert.All(names, name => Assert.Null(NameRules.GetNameError(name, "name")));
    }

    [Theory]
    [InlineData("Operator")]
    [InlineData("READER")]
    public void WhenARoleNameDiffersFromABuiltInRoleInCase_ThenItIsNotBuiltIn(string name)
    {
        // Act & Assert
        Assert.False(BuiltInRoles.IsBuiltIn(name));
    }
}
