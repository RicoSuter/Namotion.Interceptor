using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Host.Services.Navigation;
using HomeBlaze.Host.Services.Tests.Navigation.Models;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Interceptor.Tracking.Recorder;
using Xunit;

namespace HomeBlaze.Host.Services.Tests.Navigation;

/// <summary>The navigation of viewers over one shared tree.</summary>
public sealed class ViewerNavigationTests : IDisposable
{
    private readonly IInterceptorSubjectContext _context;
    private readonly NavigationTreeOptions _options = new();
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly SubjectPathResolver _pathResolver;
    private readonly NavigationTreeService _service;
    private readonly NavigationTestPage _kitchen;
    private readonly NavigationTestPage _garage;
    private readonly NavigationTestTopBarPage _topBarGarage;
    private readonly NavigationTestFolder _root;

    public ViewerNavigationTests()
    {
        _context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithReadPropertyRecorder()
            .WithRegistry();

        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(ViewerNavigationTests).Assembly);
        _pathResolver = new SubjectPathResolver(_context, () => _root);
        _context.AddService<ISubjectPathResolver>(_pathResolver);
        _service = new NavigationTreeService(new SubjectComponentRegistry(typeProvider), _pathResolver, _timeProvider, _options);

        _kitchen = new NavigationTestPage(_context);
        _garage = new NavigationTestPage(_context);
        _topBarGarage = new NavigationTestTopBarPage(_context);
        _root = new NavigationTestFolder(_context)
        {
            Children = new() { ["Garage"] = _garage, ["Kitchen"] = _kitchen, ["TopBarGarage"] = _topBarGarage }
        };
    }

    public void Dispose() => _service.Dispose();

    private ViewerNavigation CreateNavigation(IUserPermissions permissions)
        => new(_service, permissions, NullLogger<ViewerNavigation>.Instance);

    private void AdvancePastNextBuild() => _timeProvider.Advance(_options.MinimumGap + _options.Debounce);

    // The properties that a render of a component that shows the navigation reads.
    private List<PropertyReference> GetReadProperties(ViewerNavigation navigation)
    {
        var reader = new RecordingTarget();
        using (ReadPropertyRecorder.RecordOnCurrentThread(reader))
        {
            navigation.GetTree(_root);
        }

        return reader.Reads.Distinct().ToList();
    }

    private void AttachToRoot(string key, IInterceptorSubject subject)
        => _root.Children = new Dictionary<string, IInterceptorSubject>(_root.Children) { [key] = subject };

    private static string[] GetPaths(NavigationTree tree)
        => tree.Items.Select(node => node.Item.Path).Concat(tree.AppBarItems.Select(item => "top bar " + item.Path)).ToArray();

    [Fact]
    public void WhenTwoViewersShareTheTree_ThenEachIsShownOnlyItsPagesFromOneBuild()
    {
        // Arrange
        var administrator = CreateNavigation(new TestUserPermissions());
        var guest = CreateNavigation(new TestUserPermissions { NotReadable = { _garage, _topBarGarage } });

        // Act
        var administratorPaths = GetPaths(administrator.GetTree(_root));
        var guestPaths = GetPaths(guest.GetTree(_root));
        var administratorPathsAgain = GetPaths(administrator.GetTree(_root));

        // Assert
        Assert.Equal(["/Garage", "/Kitchen", "/TopBarGarage", "top bar /TopBarGarage"], administratorPaths);
        Assert.Equal(["/Kitchen"], guestPaths);
        Assert.Equal(administratorPaths, administratorPathsAgain);
        Assert.Equal(1, _service.BuildCount);
    }

    [Fact]
    public async Task WhenViewersReadTheTreeConcurrently_ThenNoneIsShownThePagesOfAnother()
    {
        // Arrange
        var guests = Enumerable.Range(0, 8)
            .Select(index => (Hidden: index % 2 == 0 ? _garage : _kitchen, Shown: index % 2 == 0 ? "/Kitchen" : "/Garage"))
            .Select(guest => (Navigation: CreateNavigation(new TestUserPermissions { NotReadable = { guest.Hidden, _topBarGarage } }), guest.Shown))
            .ToList();

        // Act
        var results = await Task.WhenAll(guests.Select(guest => DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            for (var iteration = 0; iteration < 2_000; iteration++)
            {
                if (GetPaths(guest.Navigation.GetTree(_root)) is not [var path] || path != guest.Shown)
                {
                    return false;
                }
            }

            return true;
        })));

        // Assert
        Assert.All(results, Assert.True);
    }

    [Fact]
    public void WhenThePermissionsChange_ThenTheNextTreeFollowsThemWithoutABuild()
    {
        // Arrange
        var permissions = new TestUserPermissions();
        var navigation = CreateNavigation(permissions);
        var before = navigation.GetTree(_root);

        // Act
        permissions.NotReadable.UnionWith([_garage, _topBarGarage]);
        var restricted = navigation.GetTree(_root);
        permissions.NotReadable.Clear();
        var restored = navigation.GetTree(_root);

        // Assert
        Assert.Equal(["/Kitchen"], GetPaths(restricted));
        Assert.Equal(GetPaths(before), GetPaths(restored));
        Assert.Equal(1, _service.BuildCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenABuildEnds_ThenAReaderOfTheNavigationIsNotifiedOnceWhetherItPublishesATreeOrNot(bool isPublished)
    {
        // Arrange: what a viewer may read can depend on a subject that the navigation does not show. The menu and the top
        // bar are readers of their own, so a tab filters twice for each build.
        var navigation = CreateNavigation(new TestUserPermissions());
        navigation.GetTree(_root);
        var changeCount = 0;
        var subscriptions = GetReadProperties(navigation)
            .Select(property => property.SubscribeInline((in SubjectPropertyChange _) => Interlocked.Increment(ref changeCount)))
            .ToList();

        // Act
        AttachToRoot("Added", isPublished ? new NavigationTestPage(_context) : new NavigationTestDevice(_context));
        AdvancePastNextBuild();

        // Assert
        Assert.Equal(2, _service.BuildCount);
        Assert.Equal(isPublished ? 2 : 1, _service.PublishCount);
        Assert.Equal(1, Volatile.Read(ref changeCount));
        subscriptions.ForEach(subscription => subscription.Dispose());
    }

    [Fact]
    public void WhenBuildsKeepFailing_ThenAReaderIsNotifiedAfterEachAndTheLastTreeIsFilteredAgain()
    {
        // Arrange
        var failing = new NavigationTestFailingFolder(_context) { Children = new() { ["Page"] = new NavigationTestPage(_context) } };
        AttachToRoot("Failing", failing);
        var permissions = new TestUserPermissions();
        var navigation = CreateNavigation(permissions);
        var shown = GetPaths(navigation.GetTree(_root));
        var changeCount = 0;
        var subscriptions = GetReadProperties(navigation)
            .Select(property => property.SubscribeInline((in SubjectPropertyChange _) => Interlocked.Increment(ref changeCount)))
            .ToList();

        // Act: the structure change that fails the builds also makes a page unreadable.
        failing.IsFailing = true;
        permissions.NotReadable.Add(_garage);
        AttachToRoot("Added", new NavigationTestPage(_context));
        AdvancePastNextBuild();
        var buildCountAfterFirstFailure = _service.BuildCount;
        var changeCountAfterFirstFailure = Volatile.Read(ref changeCount);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Assert
        Assert.Equal(1, _service.PublishCount);
        Assert.Equal(buildCountAfterFirstFailure - 1, changeCountAfterFirstFailure);
        Assert.True(_service.BuildCount > buildCountAfterFirstFailure);
        Assert.Equal(_service.BuildCount - 1, Volatile.Read(ref changeCount));
        Assert.Equal(shown.Except(["/Garage"]), GetPaths(navigation.GetTree(_root)));

        // Act & Assert: a build that succeeds shows the change.
        failing.IsFailing = false;
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        Assert.Contains("/Added", GetPaths(navigation.GetTree(_root)));
        subscriptions.ForEach(subscription => subscription.Dispose());
    }

    [Fact]
    public void WhenABuildSucceedsWhileANewReaderStillReadsAFailedOne_ThenTheReaderIsNotified()
    {
        // Arrange
        var failing = new NavigationTestFailingFolder(_context) { Children = new() { ["Page"] = new NavigationTestPage(_context) } };
        AttachToRoot("Failing", failing);
        CreateNavigation(new TestUserPermissions()).GetTree(_root);
        failing.IsFailing = true;
        AttachToRoot("Added", new NavigationTestPage(_context));
        AdvancePastNextBuild();
        failing.IsFailing = false;

        // Act: the build succeeds when the first render of a new tab starts to follow the structure. The render subscribes
        // each property before its value is read.
        var pathsVersion = GetPathsVersionProperty();
        var changeCount = 0;
        var subscriptions = new Dictionary<PropertyReference, IDisposable>();
        var reader = new RecordingTarget(property =>
        {
            if (!subscriptions.ContainsKey(property))
            {
                subscriptions.Add(property, property.SubscribeInline((in SubjectPropertyChange _) => Interlocked.Increment(ref changeCount)));
            }

            if (property == pathsVersion && _service.PublishCount == 1)
            {
                _timeProvider.Advance(TimeSpan.FromMinutes(1));
            }
        });
        using (ReadPropertyRecorder.RecordOnCurrentThread(reader))
        {
            CreateNavigation(new TestUserPermissions()).GetTree(_root);
        }

        // Assert: it renders again, which stops following the structure.
        Assert.Equal(2, _service.PublishCount);
        Assert.Equal(1, Volatile.Read(ref changeCount));
        Assert.DoesNotContain(pathsVersion, GetReadProperties(CreateNavigation(new TestUserPermissions())));
        foreach (var subscription in subscriptions.Values)
        {
            subscription.Dispose();
        }
    }

    private PropertyReference GetPathsVersionProperty()
    {
        var reader = new RecordingTarget();
        using (ReadPropertyRecorder.RecordOnCurrentThread(reader))
        {
            _ = _pathResolver.PathsVersion;
        }

        return Assert.Single(reader.Reads);
    }

    [Fact]
    public void WhenTheTreeIsTheSameAsBefore_ThenARenderStillFollowsWhatThePermissionsRead()
    {
        // Arrange
        var permissions = new Mock<IUserPermissions>();
        permissions
            .Setup(viewer => viewer.CanRead(It.IsAny<RegisteredSubject>()))
            .Returns((RegisteredSubject _) => _pathResolver.PathsVersion >= 0);
        var navigation = CreateNavigation(permissions.Object);
        var first = navigation.GetTree(_root);

        // Act
        var readProperties = GetReadProperties(navigation);

        // Assert
        Assert.Contains(GetPathsVersionProperty(), readProperties);
        Assert.Same(first, navigation.GetTree(_root));
    }

    [Fact]
    public void WhenNothingCanBePublished_ThenTheBuildIsRetriedUntilTheReadersAreNotified()
    {
        // Arrange
        var navigation = CreateNavigation(new TestUserPermissions());
        navigation.GetTree(_root);
        var isFailing = true;
        var changeCount = 0;
        var subscriptions = GetReadProperties(navigation)
            .Select(property => property.SubscribeInline((in SubjectPropertyChange _) =>
            {
                if (Volatile.Read(ref isFailing))
                {
                    throw new InvalidOperationException("Nothing can be published.");
                }

                Interlocked.Increment(ref changeCount);
            }))
            .ToList();

        // Act
        AttachToRoot("Added", new NavigationTestPage(_context));
        _timeProvider.Advance(TimeSpan.FromMinutes(1));
        var publishCountWhileFailing = _service.PublishCount;
        Volatile.Write(ref isFailing, false);
        _timeProvider.Advance(TimeSpan.FromMinutes(1));

        // Assert
        Assert.Equal(1, publishCountWhileFailing);
        Assert.Equal(2, _service.PublishCount);
        Assert.Equal(1, Volatile.Read(ref changeCount));
        Assert.Contains("/Added", GetPaths(navigation.GetTree(_root)));
        subscriptions.ForEach(subscription => subscription.Dispose());
    }

    [Fact]
    public void WhenTheCheckOfASubjectKeepsThrowing_ThenEachViewerLogsItOnce()
    {
        // Arrange
        var permissions = CreatePermissionsThatFailFor<NavigationTestTopBarPage>();
        var logger = new Mock<ILogger<ViewerNavigation>>();
        var navigation = new ViewerNavigation(_service, permissions.Object, logger.Object);
        var otherLogger = new Mock<ILogger<ViewerNavigation>>();
        var otherNavigation = new ViewerNavigation(_service, permissions.Object, otherLogger.Object);

        // Act
        var first = navigation.GetTree(_root);
        var second = navigation.GetTree(_root);
        AttachToRoot("AnotherTopBarPage", new NavigationTestTopBarPage(_context));
        AdvancePastNextBuild();
        navigation.GetTree(_root);
        navigation.GetTree(_root);
        otherNavigation.GetTree(_root);

        // Assert
        Assert.Equal(["/Garage", "/Kitchen"], GetPaths(first));
        Assert.Same(first, second);
        Assert.Equal(2, logger.Invocations.Count(invocation => invocation.Method.Name == nameof(ILogger.Log)));
        Assert.Equal(2, otherLogger.Invocations.Count(invocation => invocation.Method.Name == nameof(ILogger.Log)));
    }

    [Fact]
    public void WhenASubjectWhoseCheckThrewIsDetached_ThenItIsReleased()
    {
        // Arrange
        var permissions = CreatePermissionsThatFailFor<NavigationTestNamedPage>();
        var navigation = new ViewerNavigation(_service, permissions.Object, NullLogger<ViewerNavigation>.Instance);
        var failing = AttachFailingPageAndGetTree(navigation);

        // Act
        DetachFromRoot("Failing");
        AdvancePastNextBuild();
        navigation.GetTree(_root);
        permissions.Invocations.Clear();
        for (var attempt = 0; attempt < 10 && failing.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        // Assert
        Assert.False(failing.IsAlive);
        GC.KeepAlive(navigation);
    }

    // These two are methods of their own, so that no local of the test keeps the page alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void DetachFromRoot(string key)
    {
        var children = new Dictionary<string, IInterceptorSubject>(_root.Children);
        children.Remove(key);
        _root.Children = children;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference AttachFailingPageAndGetTree(ViewerNavigation navigation)
    {
        var failing = new NavigationTestNamedPage(_context);
        AttachToRoot("Failing", failing);
        Assert.DoesNotContain("/Failing", GetPaths(navigation.GetTree(_root)));
        return new WeakReference(failing);
    }

    private static Mock<IUserPermissions> CreatePermissionsThatFailFor<TSubject>()
    {
        var permissions = new Mock<IUserPermissions>();
        permissions
            .Setup(viewer => viewer.CanRead(It.IsAny<RegisteredSubject>()))
            .Returns((RegisteredSubject subject) => subject.Subject is TSubject ? throw new InvalidOperationException() : true);
        return permissions;
    }

    [Fact]
    public void WhenAPageIsAttached_ThenOnlyAViewerWhoMayReadItIsShownIt()
    {
        // Arrange
        var added = new NavigationTestPage(_context);
        var administrator = CreateNavigation(new TestUserPermissions());
        var guest = CreateNavigation(new TestUserPermissions { NotReadable = { added } });
        administrator.GetTree(_root);
        var guestBefore = guest.GetTree(_root);

        // Act
        AttachToRoot("Added", added);
        AdvancePastNextBuild();

        // Assert
        Assert.Contains("/Added", GetPaths(administrator.GetTree(_root)));
        Assert.Equal(GetPaths(guestBefore), GetPaths(guest.GetTree(_root)));
    }

    [Fact]
    public void WhenTheHostServicesAreRegistered_ThenEachScopeHasANavigationOfItsOwnAndSeesNothingByDefault()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHomeBlazeHostServices();
        services.AddSingleton(_service);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        // Act
        var navigation = first.ServiceProvider.GetRequiredService<ViewerNavigation>();

        // Assert
        Assert.NotSame(navigation, second.ServiceProvider.GetRequiredService<ViewerNavigation>());
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<ViewerNavigation>());
        Assert.Empty(GetPaths(navigation.GetTree(_root)));
    }

    [Fact]
    public void WhenAnotherAssemblyUsesTheTreeService_ThenItGetsNoUnfilteredTree()
    {
        // Act
        var publicMembers = typeof(NavigationTreeService).GetMembers()
            .Where(member => member is System.Reflection.MethodInfo { ReturnType: var type } && type == typeof(NavigationTree));

        // Assert
        Assert.Empty(publicMembers);
    }
}
