using Xunit;

namespace HomeBlaze.Authorization.Abstractions.Tests;

public class ActThroughResultTests
{
    [Fact]
    public void WhenRolesAreMissing_ThenTheRefusalNamesThemFirst()
    {
        // Arrange
        var result = new ActThroughResult(false, ["operator"], ["nocellar"]);

        // Act
        var refusal = result.GetRefusal("You hold not:", "Missing deny roles:");

        // Assert
        Assert.Equal("You hold not: operator.", refusal);
    }

    [Fact]
    public void WhenOnlyRolesWithDenyRulesAreMissing_ThenTheRefusalNamesThem()
    {
        // Act
        var refusal = new ActThroughResult(false, [], ["nocellar", "nogarage"]).GetRefusal("You hold not:", "Missing deny roles:");

        // Assert
        Assert.Equal("Missing deny roles: nocellar, nogarage.", refusal);
    }

    [Fact]
    public void WhenActingThroughIsAllowed_ThenThereIsNoRefusal()
    {
        // Act
        var refusal = new ActThroughResult(true, [], []).GetRefusal("a", "b");

        // Assert
        Assert.Null(refusal);
    }

    [Fact]
    public void WhenAnAllowedResultNamesMissingRoles_ThenThereIsNoRefusal()
    {
        // Act
        var refusal = new ActThroughResult(true, ["operator"], []).GetRefusal("a", "b");

        // Assert
        Assert.Null(refusal);
    }
}
