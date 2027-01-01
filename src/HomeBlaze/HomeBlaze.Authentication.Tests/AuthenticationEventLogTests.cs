using HomeBlaze.Authentication.Internal;
using HomeBlaze.Authentication.Users;
using Xunit;

namespace HomeBlaze.Authentication.Tests;

public class AuthenticationEventLogTests
{
    // The values as numbers, as the action type is internal.
    public static TheoryData<int> Actions => [.. Enum.GetValues<UserAction>().Select(action => (int)action)];

    [Theory]
    [MemberData(nameof(Actions))]
    public void WhenAnyChangeOfAUserIsLogged_ThenItHasItsOwnDescription(int actionValue)
    {
        // Arrange
        var action = (UserAction)actionValue;

        // Act
        var description = AuthenticationEventLog.DescribeChange(new UserChange(action), roleNames: null);

        // Assert
        Assert.False(string.IsNullOrWhiteSpace(description));
        Assert.DoesNotContain(action.ToString(), description, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenAnUnknownChangeIsLogged_ThenItIsDescribedWithoutThrowing()
    {
        // Act
        var description = AuthenticationEventLog.DescribeChange(new UserChange((UserAction)int.MaxValue), roleNames: null);

        // Assert
        Assert.Equal($"changed ({int.MaxValue})", description);
    }
}
