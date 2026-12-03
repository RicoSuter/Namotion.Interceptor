using Namotion.Interceptor.Authorization.Tests.Models;
using static Namotion.Interceptor.Authorization.Tests.Policies;
using static Namotion.Interceptor.Authorization.Tests.TestGraph;

namespace Namotion.Interceptor.Authorization.Tests;

public class BrokenAttributeTests
{
    private static readonly PermissionAction[] Read = [PermissionAction.Read];

    [Theory]
    [InlineData("**/Unit")]
    [InlineData("Value/**")]
    public void WhenAnAttributesPropertyIsMissingOrTheAttributesNameEachOther_ThenRulesWithPathsAreEvaluatedWithoutThrowing(string pattern)
    {
        // Arrange
        var orphanHolder = new OrphanAttributeHolder(CreateContext()) { Value = "x" };
        var cyclicHolder = new CyclicAttributeHolder(CreateContext()) { Value = "x" };
        var orphan = Member(orphanHolder, nameof(OrphanAttributeHolder.Missing_Unit));
        var cyclic = Member(cyclicHolder, nameof(CyclicAttributeHolder.A));
        var orphanPolicy = Compile(orphanHolder, Role("Reader", allow: [Rule(Read, paths: [pattern])], deny: [Rule(Read, paths: [pattern])]));
        var cyclicPolicy = Compile(cyclicHolder, Role("Reader", allow: [Rule(Read, paths: [pattern])], deny: [Rule(Read, paths: [pattern])]));

        // Act
        var exception = Record.Exception(() =>
        {
            orphanPolicy.CanRead(orphan);
            orphanPolicy.Explain(orphan, PermissionAction.Read);
            orphanPolicy.IsVisible(orphan.Parent);
            cyclicPolicy.CanRead(cyclic);
            cyclicPolicy.Explain(cyclic, PermissionAction.Read);
            cyclicPolicy.IsVisible(cyclic.Parent);
        });

        // Assert
        Assert.Null(exception);
    }
}
