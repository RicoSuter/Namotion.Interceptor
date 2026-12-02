using HomeBlaze.Authorization.Internal;
using HomeBlaze.Authorization.Tests.Subjects;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Paths;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class PathPatternChecksTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenAnotherSubjectWithoutParentsHoldsTheEntry_ThenOnlyTheRootIsCheckedForTheWarning(bool isEntryBelowRoot)
    {
        // Arrange
        var context = TestContext.Create();
        var root = new TestRoot(context);
        var otherSubject = new TestRoot(context);
        var holder = isEntryBelowRoot ? root : otherSubject;
        holder.Children = new Dictionary<string, IInterceptorSubject> { ["Kitchen"] = new TagTestSubject() };

        var role = new AuthorizationRole
        {
            Name = "Custom",
            Deny = [new PermissionRule { Paths = ["/Kitchen"], Actions = [PermissionAction.Read] }]
        };

        // Act
        var warning = PathPatternChecks.GetWarning(role, root.TryGetRegisteredSubject()!, new DefaultPathProvider('/'));

        // Assert
        Assert.Equal(isEntryBelowRoot, warning is not null);
    }
}
