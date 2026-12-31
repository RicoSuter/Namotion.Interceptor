using Namotion.Interceptor.AspNetCore.Extensions;
using Namotion.Interceptor.AspNetCore.Tests.Models;

namespace Namotion.Interceptor.AspNetCore.Tests;

public class FindPropertyFromJsonPathTests
{
    [Fact]
    public void WhenPathHasCollectionIndex_ThenResolvesPropertyOfCollectionItem()
    {
        // Arrange
        var machine = CreateMachine();

        // Act
        var (subject, property) = machine.FindPropertyFromJsonPath("queue[1].waterAmount");

        // Assert
        Assert.Same(machine.Queue[1], subject);
        Assert.Equal(nameof(Recipe.WaterAmount), property.Name);
    }

    [Fact]
    public void WhenPathHasStringDictionaryKey_ThenResolvesPropertyOfDictionaryEntry()
    {
        // Arrange
        var machine = CreateMachine();

        // Act
        var (subject, property) = machine.FindPropertyFromJsonPath("recipes[Espresso].waterAmount");

        // Assert
        Assert.Same(machine.Recipes["Espresso"], subject);
        Assert.Equal(nameof(Recipe.WaterAmount), property.Name);
    }

    [Fact]
    public void WhenPathHasIntegerDictionaryKey_ThenResolvesPropertyOfDictionaryEntry()
    {
        // Arrange
        var machine = CreateMachine();

        // Act
        var (subject, property) = machine.FindPropertyFromJsonPath("slots[42].waterAmount");

        // Assert
        Assert.Same(machine.Slots[42], subject);
        Assert.Equal(nameof(Recipe.WaterAmount), property.Name);
    }

    [Theory]
    [InlineData("recipes[Latte].waterAmount")]
    [InlineData("slots[7].waterAmount")]
    [InlineData("slots[abc].waterAmount")]
    [InlineData("queue[abc].waterAmount")]
    [InlineData("queue[5].waterAmount")]
    [InlineData("queue[-1].waterAmount")]
    [InlineData("name[0].length")]
    public void WhenIndexDoesNotAddressAnItem_ThenReturnsNotFound(string path)
    {
        // Arrange
        var machine = CreateMachine();

        // Act
        var (subject, _) = machine.FindPropertyFromJsonPath(path);

        // Assert
        Assert.Null(subject);
    }

    private static Machine CreateMachine()
    {
        return new Machine
        {
            Recipes = new Dictionary<string, Recipe>
            {
                ["Espresso"] = new Recipe { WaterAmount = 30 }
            },
            Slots = new Dictionary<int, Recipe>
            {
                [42] = new Recipe { WaterAmount = 40 }
            },
            Queue = [new Recipe { WaterAmount = 10 }, new Recipe { WaterAmount = 20 }]
        };
    }
}
