using Namotion.Interceptor.Authorization.Tests.Models;
using static Namotion.Interceptor.Authorization.Tests.Policies;

namespace Namotion.Interceptor.Authorization.Tests;

public class MayAllowTests
{
    /// <summary>Operation and query are tags of the application; operation is an opt-in tag, query is not.</summary>
    private static readonly IMemberTagProvider Tags = new DelegateTagProvider(_ => [], ["query"], ["operation"]);

    [Fact]
    public void WhenARoleAllowsExecuteOnTagOperation_ThenMayAllowForOperationIsTrueAndForQueryFalse()
    {
        // Arrange
        var policy = CompilePolicy(Role("Operator", allow: [Rule([Execute], tags: ["operation"])]));

        // Act
        var forOperation = policy.MayAllow(Execute, "operation");
        var forQuery = policy.MayAllow(Execute, "query");
        var forAnyTag = policy.MayAllow(Execute);

        // Assert
        Assert.True(forOperation);
        Assert.False(forQuery);
        Assert.True(forAnyTag);
    }

    [Fact]
    public void WhenARuleWithoutTagsAllowsRead_ThenMayAllowReadForAnOptInTagIsFalse()
    {
        // Arrange
        var policy = CompilePolicy(Role("Reader", allow: [Rule(Read)]));

        // Act
        var forOptInTag = policy.MayAllow(PermissionAction.Read, "operation");
        var forOtherTag = policy.MayAllow(PermissionAction.Read, "query");
        var forNoTag = policy.MayAllow(PermissionAction.Read);

        // Assert
        Assert.False(forOptInTag);
        Assert.True(forOtherTag);
        Assert.True(forNoTag);
    }

    [Fact]
    public void WhenARuleNamesTheOptInTag_ThenMayAllowForItIsTrue()
    {
        // Arrange
        var policy = CompilePolicy(Role("Reader", allow: [Rule(Read, tags: ["OPERATION"])]));

        // Act
        var forOptInTag = policy.MayAllow(PermissionAction.Read, "Operation");

        // Assert
        Assert.True(forOptInTag);
    }

    [Fact]
    public void WhenARuleNamesAnotherTag_ThenMayAllowForAnUnnamedNonOptInTagIsFalse()
    {
        // Arrange
        var policy = CompilePolicy(Role("Reader", allow: [Rule(Read, tags: ["operation"])]));

        // Act
        var forNonOptInTag = policy.MayAllow(PermissionAction.Read, "QUERY");

        // Assert
        Assert.False(forNonOptInTag);
    }

    [Fact]
    public void WhenARuleNamesANonOptInTag_ThenMayAllowForItIsTrue()
    {
        // Arrange
        var policy = CompilePolicy(Role("Reader", allow: [Rule(Read, tags: ["query"])]));

        // Act
        var forNonOptInTag = policy.MayAllow(PermissionAction.Read, "Query");

        // Assert
        Assert.True(forNonOptInTag);
    }

    [Fact]
    public void WhenNoRuleListsTheAction_ThenMayAllowIsFalse()
    {
        // Arrange
        var policy = CompilePolicy(Role("Reader", allow: [Rule(Read)]));

        // Act
        var forWrite = policy.MayAllow(PermissionAction.Write);
        var forExecuteWithTag = policy.MayAllow(Execute, "query");

        // Assert
        Assert.False(forWrite);
        Assert.False(forExecuteWithTag);
    }

    [Fact]
    public void WhenOnlyADenyRuleListsTheAction_ThenMayAllowIsFalse()
    {
        // Arrange
        var policy = CompilePolicy(Role("Reader", allow: [Rule(Read)], deny: [Rule(Write)]));

        // Act
        var forWrite = policy.MayAllow(PermissionAction.Write);

        // Assert
        Assert.False(forWrite);
    }

    [Fact]
    public void WhenADenyRuleCoversTheAllowedAction_ThenMayAllowIsStillTrue()
    {
        // Arrange
        var policy = CompilePolicy(Role("Reader", allow: [Rule(Read)], deny: [Rule(Read, paths: ["**"])]));

        // Act
        var forRead = policy.MayAllow(PermissionAction.Read);

        // Assert
        Assert.True(forRead);
    }

    [Fact]
    public void WhenAnIncludedRoleAllowsTheAction_ThenMayAllowIsTrue()
    {
        // Arrange
        var included = Role("Operator", allow: [Rule([Execute], tags: ["operation"])]);
        var including = Role("Reader", allow: [Rule(Read)], includes: ["Operator"]);
        var policy = AuthorizationDefinition.Create([included, including], [], KnownActions, SlashPaths, new Home(), Tags).Compile(["Reader"]);

        // Act
        var forOperation = policy.MayAllow(Execute, "operation");

        // Assert
        Assert.True(forOperation);
    }

    [Fact]
    public void WhenThePolicyIsDenyAll_ThenMayAllowIsFalse()
    {
        // Arrange
        var policy = AuthorizationPolicy.DenyAll;

        // Act
        var forRead = policy.MayAllow(PermissionAction.Read);
        var forTag = policy.MayAllow(Execute, "operation");

        // Assert
        Assert.False(forRead);
        Assert.False(forTag);
    }

    [Fact]
    public void WhenTheActionIsUnknown_ThenMayAllowThrows()
    {
        // Arrange
        var policy = CompilePolicy(Role("Reader", allow: [Rule(Read)]));

        // Act & Assert
        Assert.Throws<ArgumentException>(() => policy.MayAllow(new PermissionAction("unknown")));
    }

    [Fact]
    public void WhenCalled_ThenItAllocatesNothing()
    {
        // Arrange
        var policy = CompilePolicy(Role("Reader", allow: [Rule(Read), Rule([Execute], tags: ["operation"])]));
        var answers = policy.MayAllow(Execute, "operation") ? 1 : 0;

        // Act
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            answers += (policy.MayAllow(PermissionAction.Read, "query") ? 1 : 0) + (policy.MayAllow(Execute, "OPERATION") ? 1 : 0);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.Equal(201, answers);
        Assert.Equal(0, allocated);
    }

    private static AuthorizationPolicy CompilePolicy(AuthorizationRole role)
        => AuthorizationDefinition.Create([role], [], KnownActions, SlashPaths, new Home(), Tags).Compile([role.Name]);
}
