using Xunit;
using HomeBlaze.Authorization.Internal;

namespace HomeBlaze.Authorization.Tests;

public class RoleNameSetTests
{
    [Fact]
    public void WhenNamesRepeatAndAreUnordered_ThenTheSetIsSortedAndDistinct()
    {
        // Arrange
        var roleNames = new List<string> { "b", "a", "b", "B", "a" };

        // Act
        var set = RoleNameSet.TryCreate(roleNames);

        // Assert
        Assert.NotNull(set);
        Assert.Equal(["B", "a", "b"], set.Names);
    }

    [Fact]
    public void WhenTheCollectionIsEmpty_ThenTheSetIsEmpty()
    {
        // Act
        var set = RoleNameSet.TryCreate(Array.Empty<string>());

        // Assert
        Assert.NotNull(set);
        Assert.Empty(set.Names);
    }
}
