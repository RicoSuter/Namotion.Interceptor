using Namotion.Interceptor.Authorization.Tests.Models;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking.Lifecycle;
using static Namotion.Interceptor.Authorization.Tests.Policies;
using static Namotion.Interceptor.Authorization.Tests.TestGraph;

namespace Namotion.Interceptor.Authorization.Tests;

public class ConfiguredRootTests
{
    [Fact]
    public void WhenTwoSubjectsAreParentlessInOneRegistry_ThenOnlyTheConfiguredRootHasAnAbsolutePath()
    {
        // Arrange
        var context = CreateContext();
        var root = new Home(context);
        var other = new Home(context);
        var policy = AuthorizationDefinition.Create(
            [Role("Reader", allow: [Rule([PermissionAction.Read], paths: ["/*"])])], [],
            KnownActions, SlashPaths, root).Compile(["Reader"]);

        // Act
        var canReadRoot = policy.CanRead(Member(root, nameof(Home.Wifi)));
        var canReadOther = policy.CanRead(Member(other, nameof(Home.Wifi)));

        // Assert
        Assert.True(canReadRoot);
        Assert.False(canReadOther);
        Assert.False(policy.IsVisible(Registered(other)));
    }

    [Fact]
    public void WhenAPathFreeRuleAllowsAMemberOfAnotherRoot_ThenItsSubjectIsStillHidden()
    {
        // Arrange
        var context = CreateContext();
        var root = new Home(context);
        var other = new Home(context);
        var member = Member(other, nameof(Home.Wifi));
        var policy = Compile(root, Role("Reader", allow: [Rule([PermissionAction.Read])]));

        // Act
        var decision = policy.ExplainVisibility(member.Parent);

        // Assert
        Assert.True(policy.CanRead(member));
        Assert.True(decision.HasReadableMember);
        Assert.False(decision.IsVisible);
    }

    [Fact]
    public void WhenTheConfiguredRootIsRegisteredAgain_ThenOnlyItsCurrentRegistrationHasAPath()
    {
        // Arrange
        var context = CreateContext();
        var root = new Home(context);
        var first = Member(root, nameof(Home.Wifi));
        var policy = Compile(root, Role("Reader", allow: [Rule([PermissionAction.Read], paths: ["/*"])]));
        var subjectContext = ((IInterceptorSubject)root).Context;

        // Act
        subjectContext.RemoveFallbackContext(context);
        subjectContext.AddFallbackContext(context);
        var current = Member(root, nameof(Home.Wifi));

        // Assert
        Assert.NotSame(first.Parent, current.Parent);
        Assert.False(policy.CanRead(first));
        Assert.False(policy.IsVisible(first.Parent));
        Assert.True(policy.CanRead(current));
        Assert.True(policy.IsVisible(current.Parent));
    }

    [Fact]
    public void WhenADetachHandlerReparentsAChild_ThenItsCurrentPathFollowsTheSurvivingParent()
    {
        // Arrange
        var context = CreateContext();
        var light = new Light();
        var room = new Room { Lights = new Dictionary<string, Light> { ["Desk"] = light } };
        var home = new Home(context) { Rooms = new Dictionary<string, Room> { ["Office"] = room } };
        var member = Member(light, nameof(Light.Brightness));
        var policy = Compile(home, Role("Reader", allow: [Rule([PermissionAction.Read], paths: ["/Spare/*", "/Spare"])]));
        context.AddService(new OnRoomDetach(room, () => home.Spare = light));
        Assert.False(policy.CanRead(member));

        // Act
        home.Rooms = [];

        // Assert
        Assert.Same(member.Parent, Registered(light));
        Assert.True(policy.CanRead(member));
        Assert.True(policy.IsVisible(member.Parent));
    }

    [RunsAfter(typeof(SubjectRegistry))]
    [RunsBefore(typeof(ContextInheritanceHandler))]
    private sealed class OnRoomDetach(Room room, Action reparent) : ILifecycleHandler
    {
        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
            if (change.IsContextDetach && ReferenceEquals(change.Subject, room))
            {
                reparent();
            }
        }
    }
}
