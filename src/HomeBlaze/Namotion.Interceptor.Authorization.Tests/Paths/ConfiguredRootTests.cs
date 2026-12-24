using Namotion.Interceptor.Authorization.Tests.Models;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Lifecycle;
using static Namotion.Interceptor.Authorization.Tests.Policies;
using static Namotion.Interceptor.Authorization.Tests.TestGraph;

namespace Namotion.Interceptor.Authorization.Tests.Paths;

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
            [Role("Reader", allow: [Rule([PermissionAction.Read], paths: ["*"])])], [],
            KnownActions, SlashPaths, root, TestTags.Default).Compile(["Reader"]);

        // Act
        var canReadRoot = policy.CanRead(Member(root, nameof(Home.Wifi)));
        var canReadOther = policy.CanRead(Member(other, nameof(Home.Wifi)));

        // Assert
        Assert.True(canReadRoot);
        Assert.False(canReadOther);
        Assert.False(policy.IsReadable(Registered(other)));
    }

    [Fact]
    public void WhenAPathFreeRuleAllowsAMemberOfAnotherRoot_ThenItsSubjectIsStillNotReadable()
    {
        // Arrange
        var context = CreateContext();
        var root = new Home(context);
        var other = new Home(context);
        var member = Member(other, nameof(Home.Wifi));
        var policy = Compile(root, Role("Reader", allow: [Rule([PermissionAction.Read])]));

        // Act
        var decision = policy.ExplainReadable(member.Parent);

        // Assert
        Assert.True(policy.CanRead(member));
        Assert.True(decision.HasReadableMember);
        Assert.False(decision.IsReadable);
    }

    [Fact]
    public void WhenTheConfiguredRootIsRegisteredAgain_ThenOnlyItsCurrentRegistrationHasAPath()
    {
        // Arrange
        var context = CreateContext();
        var root = new Home(context);
        var first = Member(root, nameof(Home.Wifi));
        var policy = Compile(root, Role("Reader", allow: [Rule([PermissionAction.Read], paths: ["*"])]));
        var subjectContext = ((IInterceptorSubject)root).Context;

        // Act
        subjectContext.RemoveFallbackContext(context);
        subjectContext.AddFallbackContext(context);
        var current = Member(root, nameof(Home.Wifi));

        // Assert
        Assert.NotSame(first.Parent, current.Parent);
        Assert.False(policy.CanRead(first));
        Assert.False(policy.IsReadable(first.Parent));
        Assert.True(policy.CanRead(current));
        Assert.True(policy.IsReadable(current.Parent));
    }

    [Fact]
    public void WhenAChildIsRegisteredAgainThroughItsContext_ThenItsOldRegistrationHasNoPathAlthoughItKeepsItsParent()
    {
        // Arrange
        var context = CreateContext();
        var wifi = new Wifi();
        var root = new Home(context) { Wifi = wifi };
        var first = Member(wifi, nameof(Wifi.Ssid));
        var policy = Compile(root, Role("Reader", allow: [Rule([PermissionAction.Read], paths: ["Wifi/*"])]));
        var wifiContext = ((IInterceptorSubject)wifi).Context;
        var rootContext = ((IInterceptorSubject)root).Context;
        Assert.True(policy.CanRead(first));

        // Act
        wifiContext.RemoveFallbackContext(rootContext);
        wifiContext.AddFallbackContext(rootContext);

        // Assert: the old registration still names the root's property, which only the check of the starting
        // registration rejects.
        Assert.NotSame(first.Parent, Registered(wifi));
        Assert.Same(Registered(root), Assert.Single(first.Parent.Parents).Property.Parent);
        Assert.False(policy.CanRead(first));
        Assert.False(policy.IsReadable(first.Parent));
    }

    [Fact]
    public void WhenARegistrationOfAnotherRegistryReachesTheConfiguredRoot_ThenItHasNoPathAndIsNotReadable()
    {
        // Arrange: the subject's context reaches the first graph's registry first, while the configured root belongs
        // to the second graph, whose registry holds a chain from the subject to it.
        var context1 = CreateContext();
        var context2 = CreateContext();
        var root1 = new Home(context1);
        var root2 = new Home(context2);
        var wifi = new Wifi();
        root1.Wifi = wifi;
        root2.Wifi = wifi;
        var inRegistry1 = Registered(wifi);
        var inRegistry2 = context2.GetService<ISubjectRegistry>().TryGetRegisteredSubject(wifi)!;
        var policy = Compile(root2, Role("Reader", allow: [Rule([PermissionAction.Read], paths: ["Wifi/*", "Wifi"])]));

        // Act
        var canReadInRegistry2 = policy.CanRead(inRegistry2.TryGetProperty(nameof(Wifi.Ssid))!);
        var isReadableInRegistry2 = policy.IsReadable(inRegistry2);

        // Assert
        Assert.NotSame(inRegistry1, inRegistry2);
        Assert.Same(root2, Assert.Single(inRegistry2.Parents).Property.Parent.Subject);
        Assert.False(canReadInRegistry2);
        Assert.False(isReadableInRegistry2);
        Assert.False(policy.CanRead(inRegistry1.TryGetProperty(nameof(Wifi.Ssid))!));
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
        var policy = Compile(home, Role("Reader", allow: [Rule([PermissionAction.Read], paths: ["Spare/*", "Spare"])]));
        context.AddService(new OnRoomDetach(room, () => home.Spare = light));
        Assert.False(policy.CanRead(member));

        // Act
        home.Rooms = [];

        // Assert
        Assert.Same(member.Parent, Registered(light));
        Assert.True(policy.CanRead(member));
        Assert.True(policy.IsReadable(member.Parent));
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
