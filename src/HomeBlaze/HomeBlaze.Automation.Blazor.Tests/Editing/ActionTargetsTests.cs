using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Automation.Blazor.Editing;

namespace HomeBlaze.Automation.Blazor.Tests.Editing;

public class ActionTargetsTests
{
    [Theory]
    [InlineData(MethodKind.Operation, false, false, true)]
    [InlineData(MethodKind.Query, false, false, false)]
    [InlineData(MethodKind.Operation, true, false, false)]
    [InlineData(MethodKind.Operation, false, true, false)]
    public void WhenTheOperationPickerChecksAMethod_ThenItOffersOnlyOperationsThatAnAutomationCanCall(
        MethodKind kind, bool requiresConfirmation, bool requiresUserInterface, bool expected)
    {
        // Arrange
        var method = new MethodMetadata(_ => null)
        {
            Kind = kind,
            RequiresConfirmation = requiresConfirmation,
            RequiresUserInterface = requiresUserInterface
        };

        // Act
        var isOffered = ActionTargets.IsCallableOperation(method);

        // Assert
        Assert.Equal(expected, isOffered);
    }
}
