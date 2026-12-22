using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Components.Abstractions.Pages;
using HomeBlaze.Host.Services.Navigation;
using HomeBlaze.Host.Services.Navigation.Building;
using HomeBlaze.Host.Services.Tests.Navigation.Models;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;
using Namotion.Interceptor.Tracking.Recorder;
using Xunit;

namespace HomeBlaze.Host.Services.Tests.Navigation;

public class NavigationTreeServiceTests : IDisposable
{
    private readonly IInterceptorSubjectContext _context;
    private readonly SubjectComponentRegistry _componentRegistry;
    private readonly SubjectPathResolver _pathResolver;
    private readonly BuildTimeProvider _timeProvider = new();
    private readonly NavigationTreeOptions _options = new();
    private readonly CountingLogger _logger = new();
    private IInterceptorSubject? _root;
    private NavigationTreeService? _service;

    public NavigationTreeServiceTests()
    {
        _context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithReadPropertyRecorder()
            .WithRegistry();

        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(NavigationTreeServiceTests).Assembly);
        _componentRegistry = new SubjectComponentRegistry(typeProvider);

        _pathResolver = new SubjectPathResolver(_context, () => _root);
        _context.AddService<ISubjectPathResolver>(_pathResolver);
    }

    public void Dispose() => _service?.Dispose();

    private NavigationTreeService CreateService(IInterceptorSubject root)
    {
        _root = root;
        _service = new NavigationTreeService(_componentRegistry, _pathResolver, _timeProvider, _options, _logger);
        return _service;
    }

    // Past the debounce and the minimum gap after the last build, so that a pending build runs.
    private void AdvancePastNextBuild() => _timeProvider.Advance(_options.MinimumGap + _options.Debounce);

    // Blocks the next build in the title getter of the page until the returned gate is released.
    private static (Task Entered, TaskCompletionSource Gate) BlockNextTitleRead(NavigationTestNamedPage page)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.TitleRead = () =>
        {
            page.TitleRead = null;
            entered.SetResult();
            gate.Task.Wait(TestTimeouts.Default);
        };

        return (entered.Task, gate);
    }

    // Gets the tree and subscribes to the holder of the published tree, which GetTree reads before it builds, so that
    // every write to it counts and throws while the failure is on.
    private static NavigationTree GetTreeAndFollowPublishes(
        NavigationTreeService service, IInterceptorSubject root, PublishFailure failure)
    {
        var target = new RecordingTarget(property => failure.Subscription ??= property.SubscribeInline(
            (in SubjectPropertyChange _) =>
            {
                Interlocked.Increment(ref failure.WriteCount);
                if (failure.IsOn)
                {
                    throw new InvalidOperationException("The tree cannot be published.");
                }
            }));

        using (ReadPropertyRecorder.RecordOnCurrentThread(target))
        {
            return service.GetTree(root);
        }
    }

    private NavigationTestFolder CreateFolder(Dictionary<string, IInterceptorSubject> children)
        => new(_context) { Children = children };

    // Advances the clock a millisecond at a time until the next build runs, and returns how many it took.
    private int AdvanceUntilNextBuild(NavigationTreeService service)
    {
        var buildCount = service.BuildCount;
        var milliseconds = 0;
        while (service.BuildCount == buildCount && milliseconds < 60_000)
        {
            _timeProvider.Advance(TimeSpan.FromMilliseconds(1));
            milliseconds++;
        }

        return milliseconds;
    }

    private void AttachPage(NavigationTestFolder folder)
        => folder.Children = new Dictionary<string, IInterceptorSubject>(folder.Children)
        {
            [$"Page{folder.Children.Count}.md"] = new NavigationTestPage(_context)
        };

    private static ImmutableDictionary<string, JsonElement> ParseMetadata(string json)
        => JsonElement.Parse(json).EnumerateObject()
            .ToImmutableDictionary(property => property.Name, property => property.Value);

    private static RegisteredSubjectProperty AddMetadata(IInterceptorSubject subject, string json)
    {
        var metadata = ParseMetadata(json);
        return subject.TryGetRegisteredSubject()!.AddProperty(
            KnownAttributes.Metadata,
            metadata.GetType(),
            _ => metadata,
            (_, value) => metadata = (ImmutableDictionary<string, JsonElement>)value!);
    }

    private static NavigationTestDevice CreateDeviceChain(IInterceptorSubjectContext context, int count)
    {
        var first = new NavigationTestDevice(context);
        var current = first;
        for (var index = 1; index < count; index++)
        {
            var next = new NavigationTestDevice(context);
            current.Child = next;
            current = next;
        }

        return first;
    }

    [Fact]
    public void WhenTreeIsReadTwice_ThenOneBuildRuns()
    {
        // Arrange
        var root = CreateFolder(new() { ["Page.md"] = new NavigationTestPage(_context) });
        var service = CreateService(root);

        // Act
        var first = service.GetTree(root);
        var second = service.GetTree(root);

        // Assert
        Assert.Equal(1, service.BuildCount);
        Assert.Equal(1, _logger.DebugCount);
        Assert.Same(first, second);
        Assert.Same(root, first.Root);
        Assert.Equal(["/Page.md"], first.Items.Select(node => node.Item.Path));
    }

    [Fact]
    public async Task WhenMetadataTitleChanges_ThenNewTreeIsPublished()
    {
        // Arrange
        var page = new NavigationTestPage(_context);
        var property = AddMetadata(page, """{ "navTitle": "Before" }""");
        var root = CreateFolder(new() { ["Page.md"] = page });
        var service = CreateService(root);
        var before = service.GetTree(root);

        // Act
        property.SetValue(ParseMetadata("""{ "navTitle": "After" }"""));
        AdvancePastNextBuild();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(root) != before);
        Assert.Equal("Before", Assert.Single(before.Items).Item.Title);
        Assert.Equal("After", Assert.Single(service.GetTree(root).Items).Item.Title);
    }

    [Fact]
    public async Task WhenALocationChangesToTheTopBar_ThenTheNewTreeShowsItInTheTopBar()
    {
        // Arrange
        var page = new NavigationTestPage(_context);
        var property = AddMetadata(page, """{ "location": "NavBar" }""");
        var root = CreateFolder(new() { ["Page.md"] = page });
        var service = CreateService(root);
        var before = service.GetTree(root);

        // Act
        property.SetValue(ParseMetadata("""{ "location": "AppBar" }"""));
        AdvancePastNextBuild();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(root) != before);
        var after = service.GetTree(root);
        Assert.Equal(NavigationLocation.NavBar, Assert.Single(before.Items).Item.Location);
        Assert.Empty(before.AppBarItems);
        Assert.DoesNotContain(after.Items, node => node.Item.Location == NavigationLocation.NavBar);
        Assert.Same(page, Assert.Single(after.AppBarItems).Subject);
    }

    [Fact]
    public async Task WhenChildOrderChanges_ThenTheNewTreeFollowsIt()
    {
        // Arrange
        var folder = CreateFolder(new()
        {
            ["a.md"] = new NavigationTestPage(_context),
            ["b.md"] = new NavigationTestPage(_context)
        });
        var root = CreateFolder(new() { ["Docs"] = folder });
        var service = CreateService(root);
        var before = service.GetTree(root);

        // Act
        folder.ChildOrder = ["b.md", "a.md"];
        AdvancePastNextBuild();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(root) != before);
        Assert.Equal(["/Docs/a.md", "/Docs/b.md"], Assert.Single(before.Items).Children.Select(node => node.Item.Path));
        Assert.Equal(
            ["/Docs/b.md", "/Docs/a.md"],
            Assert.Single(service.GetTree(root).Items).Children.Select(node => node.Item.Path));
    }

    [Fact]
    public async Task WhenNameOfASubjectWithAComputedTitleChanges_ThenNewTreeIsPublished()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Agent" };
        var root = CreateFolder(new() { ["Agent"] = page });
        var service = CreateService(root);
        var before = service.GetTree(root);

        // Act
        page.Name = "Renamed";
        AdvancePastNextBuild();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(root) != before);
        Assert.Equal("Agent", Assert.Single(before.Items).Item.Title);
        Assert.Equal("Renamed", Assert.Single(service.GetTree(root).Items).Item.Title);
    }

    [Fact]
    public async Task WhenPageIsAttachedAndDetached_ThenEachPublishesANewTree()
    {
        // Arrange
        var folder = CreateFolder(new() { ["a.md"] = new NavigationTestPage(_context) });
        var other = CreateFolder(new() { ["x.md"] = new NavigationTestPage(_context) });
        var root = CreateFolder(new() { ["Docs"] = folder, ["Other"] = other });
        var service = CreateService(root);
        var initial = service.GetTree(root);

        // Act
        folder.Children = new Dictionary<string, IInterceptorSubject>(folder.Children) { ["b.md"] = new NavigationTestPage(_context) };
        AdvancePastNextBuild();
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(root) != initial);
        var attached = service.GetTree(root);

        folder.Children = new Dictionary<string, IInterceptorSubject>();
        AdvancePastNextBuild();
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(root) != attached);
        var detached = service.GetTree(root);

        // Assert
        Assert.Equal(["/Docs/a.md", "/Docs/b.md"], attached.Items[0].Children.Select(node => node.Item.Path));
        Assert.Same(initial.Items[1], attached.Items[1]);
        Assert.Equal(["/Other"], detached.Items.Select(node => node.Item.Path));
        Assert.Same(initial.Items[1], detached.Items[0]);
        Assert.Equal(3, service.PublishCount);
    }

    [Fact]
    public async Task WhenPageIsAttachedToARootWithoutPages_ThenNewTreeIsPublished()
    {
        // Arrange
        var root = CreateFolder(new());
        var service = CreateService(root);
        var before = service.GetTree(root);

        // Act
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Page.md"] = new NavigationTestPage(_context) };
        AdvancePastNextBuild();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(root) != before);
        Assert.Empty(before.Items);
        Assert.Equal(["/Page.md"], service.GetTree(root).Items.Select(node => node.Item.Path));
    }

    [Fact]
    public void WhenAPropertyNoBuildReadChanges_ThenNothingIsBuilt()
    {
        // Arrange
        var device = new NavigationTestDevice(_context) { Title = "Device" };
        var root = CreateFolder(new() { ["Page.md"] = new NavigationTestPage(_context), ["Device"] = device });
        var service = CreateService(root);
        var before = service.GetTree(root);

        // Act
        device.Title = "Renamed";
        _timeProvider.Advance(TimeSpan.FromSeconds(5));

        // Assert
        Assert.Equal(1, service.BuildCount);
        Assert.Same(before, service.GetTree(root));
    }

    [Fact]
    public async Task WhenADeviceWithoutPagesIsAttached_ThenTreeIsBuiltButTheSameInstanceStays()
    {
        // Arrange
        var device = new NavigationTestDevice(_context);
        var root = CreateFolder(new() { ["Page.md"] = new NavigationTestPage(_context), ["Device"] = device });
        var service = CreateService(root);
        var before = service.GetTree(root);

        // Act
        device.Child = new NavigationTestDevice(_context);
        AdvancePastNextBuild();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => service.BuildCount == 2);
        Assert.Same(before, service.GetTree(root));
        Assert.Equal(1, service.PublishCount);
    }

    [Fact]
    public async Task WhenADeviceSubtreeHasNoPages_ThenItsPropertiesAreNotSubscribed()
    {
        // Arrange
        var device = new NavigationTestDevice(_context);
        var root = CreateFolder(new() { ["Page.md"] = new NavigationTestPage(_context), ["Device"] = device });
        var service = CreateService(root);
        service.GetTree(root);
        var subscriptionCount = service.SubscriptionCount;

        // Act
        device.Child = CreateDeviceChain(_context, 1000);
        AdvancePastNextBuild();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => service.BuildCount == 2);
        Assert.Equal(subscriptionCount, service.SubscriptionCount);
    }

    [Fact]
    public void WhenAnotherRootIsRequested_ThenGetTreeThrowsAndTheFollowedRootStays()
    {
        // Arrange
        var root = CreateFolder(new() { ["Page.md"] = new NavigationTestPage(_context) });
        var service = CreateService(root);
        var tree = service.GetTree(root);
        var otherRoot = CreateFolder(new() { ["Other.md"] = new NavigationTestPage(_context) });

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => service.GetTree(otherRoot));
        Assert.Same(tree, service.GetTree(root));
        Assert.Equal(1, service.BuildCount);
    }

    [Fact]
    public void WhenTheTreeIsPublished_ThenAReaderOfTheHolderIsNotified()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Before" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);

        var reader = new RecordingTarget();
        using (ReadPropertyRecorder.RecordOnCurrentThread(reader))
        {
            service.GetTree(root);
        }

        var property = Assert.Single(reader.Reads.Distinct());
        var changeCount = 0;
        using var subscription = property.SubscribeInline((in SubjectPropertyChange _) => Interlocked.Increment(ref changeCount));

        // Act
        page.Name = "First";
        AdvancePastNextBuild();
        var first = service.GetTree(root);
        page.Name = "Second";
        AdvancePastNextBuild();
        var second = service.GetTree(root);

        // Assert
        Assert.Equal("First", Assert.Single(first.Items).Item.Title);
        Assert.Equal("Second", Assert.Single(second.Items).Item.Title);
        Assert.Equal(3, service.PublishCount);
        Assert.Equal(2, Volatile.Read(ref changeCount));
    }

    [Fact]
    public void WhenAPageIsAttachedAfterAQuietPeriod_ThenItIsBuiltWithinOneMillisecond()
    {
        // Arrange
        var root = CreateFolder(new());
        var service = CreateService(root);
        service.GetTree(root);
        _timeProvider.Advance(TimeSpan.FromSeconds(5));

        // Act
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Page.md"] = new NavigationTestPage(_context) };
        var buildCountOnTheWritingThread = service.BuildCount;
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));

        // Assert
        Assert.Equal(1, buildCountOnTheWritingThread);
        Assert.Equal(2, service.BuildCount);
        Assert.Equal(["/Page.md"], service.GetTree(root).Items.Select(node => node.Item.Path));
    }

    [Fact]
    public void WhenFiveHundredPagesAreAttachedInABurst_ThenAtMostTwoBuildsRun()
    {
        // Arrange
        var root = CreateFolder(new());
        var service = CreateService(root);
        service.GetTree(root);
        _timeProvider.Advance(TimeSpan.FromSeconds(5));

        // Act
        for (var index = 0; index < 500; index++)
        {
            root.Children = new Dictionary<string, IInterceptorSubject>(root.Children)
            {
                [$"Page{index}.md"] = new NavigationTestPage(_context)
            };
            _timeProvider.Advance(TimeSpan.FromMilliseconds(1));
        }

        _timeProvider.Advance(TimeSpan.FromSeconds(5));

        // Assert
        Assert.InRange(service.BuildCount - 1, 1, 2);
        Assert.Equal(500, service.GetTree(root).Items.Length);
    }

    [Fact]
    public void WhenChangesKeepComingWithinTheDebounce_ThenABuildRunsAfterTheMaximumDelay()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Page" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);
        _timeProvider.Advance(TimeSpan.FromSeconds(5));
        page.Name = "First";
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, service.BuildCount);
        var buildCounts = new List<int>();

        // Act
        for (var index = 0; index < 150; index++)
        {
            page.Name = $"Page{index}";
            _timeProvider.Advance(TimeSpan.FromMilliseconds(20));
            buildCounts.Add(service.BuildCount);
        }

        // Assert
        Assert.Equal(2, buildCounts[98]); // 1.98 s after the first change of the batch
        Assert.Equal(3, buildCounts[99]); // 2 s after it
    }

    [Fact]
    public void WhenAChangeComesShortlyAfterABuild_ThenItsBuildWaitsForTheGap()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Page" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);
        _timeProvider.Advance(TimeSpan.FromSeconds(5));

        page.Name = "First";
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, service.BuildCount);

        // Act
        _timeProvider.Advance(TimeSpan.FromMilliseconds(10));
        page.Name = "Second";
        _timeProvider.Advance(TimeSpan.FromMilliseconds(89));
        var buildCountBeforeTheGap = service.BuildCount;
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));

        // Assert
        Assert.Equal(2, buildCountBeforeTheGap);
        Assert.Equal(3, service.BuildCount);
        Assert.Equal("Second", Assert.Single(service.GetTree(root).Items).Item.Title);
    }

    [Fact]
    public void WhenBuildsAreSlow_ThenTheGapIsTwentyTimesTheShorterOfTheLastTwo()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Page" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);
        _timeProvider.Advance(TimeSpan.FromSeconds(5));

        // The title getter runs more than once per build, so each build spends its time once.
        var durations = new Dictionary<int, TimeSpan>
        {
            [2] = TimeSpan.FromMilliseconds(50),
            [3] = TimeSpan.FromMilliseconds(40),
            [4] = TimeSpan.FromMilliseconds(50)
        };
        page.TitleRead = () =>
        {
            if (durations.Remove(service.BuildCount, out var duration))
            {
                _timeProvider.SpendDuringBuild(duration);
            }
        };

        // Act
        page.Name = "First";
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));
        var gaps = new List<int>();
        foreach (var name in new[] { "Second", "Third", "Fourth" })
        {
            page.Name = name;
            gaps.Add(AdvanceUntilNextBuild(service));
        }

        // Assert
        Assert.Equal([1000, 800, 800], gaps); // 20 x 50 ms, then 20 x the shorter of 50 and 40 ms, and of 40 and 50 ms
        Assert.Equal(5, service.BuildCount);
        Assert.Equal("Fourth", Assert.Single(service.GetTree(root).Items).Item.Title);
    }

    [Fact]
    public void WhenTheMinimumGapIsLongerThanTheAdaptiveCap_ThenItIsHonored()
    {
        // Arrange
        _options.MinimumGap = TimeSpan.FromSeconds(45);
        var page = new NavigationTestNamedPage(_context) { Name = "Page" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);

        // Act
        page.Name = "After";
        _timeProvider.Advance(TimeSpan.FromMilliseconds(44_999));
        var buildCountBeforeTheGap = service.BuildCount;
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));

        // Assert
        Assert.Equal(1, buildCountBeforeTheGap);
        Assert.Equal(2, service.BuildCount);
    }

    [Fact]
    public void WhenABuildIsVerySlow_ThenTheGapIsAtMostThirtySeconds()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Page" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);
        _timeProvider.Advance(TimeSpan.FromSeconds(5));
        page.TitleRead = () =>
        {
            page.TitleRead = null;
            _timeProvider.SpendDuringBuild(TimeSpan.FromSeconds(5));
        };
        page.Name = "Slow";
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));

        // Act
        page.Name = "After";
        _timeProvider.Advance(TimeSpan.FromMilliseconds(29_999));
        var buildCountBeforeTheCap = service.BuildCount;
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));

        // Assert
        Assert.Equal(2, buildCountBeforeTheCap);
        Assert.Equal(3, service.BuildCount);
        Assert.Equal("After", Assert.Single(service.GetTree(root).Items).Item.Title);
    }

    [Fact]
    public void WhenTheFirstBuildIsSlow_ThenItDoesNotWidenTheGap()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Page" };
        page.TitleRead = () =>
        {
            page.TitleRead = null;
            _timeProvider.SpendDuringBuild(TimeSpan.FromSeconds(5));
        };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);

        // Act
        page.Name = "After";
        _timeProvider.Advance(TimeSpan.FromMilliseconds(99));
        var buildCountBeforeTheGap = service.BuildCount;
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));

        // Assert
        Assert.Equal(1, buildCountBeforeTheGap);
        Assert.Equal(2, service.BuildCount);
        Assert.Equal("After", Assert.Single(service.GetTree(root).Items).Item.Title);
    }

    [Fact]
    public void WhenTheTimeToTheBuildIsNotAWholeMillisecond_ThenTheTimerWaitsUntilTheNextWholeMillisecond()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Page" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);

        // Act
        _timeProvider.Advance(TimeSpan.FromMilliseconds(0.5));
        page.Name = "After";

        // The timer first fires 1 ms after the change and arms itself for the remaining 98.5 ms.
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));
        _timeProvider.Advance(TimeSpan.FromMilliseconds(98.5));
        var buildCountWhenDue = service.BuildCount;
        _timeProvider.Advance(TimeSpan.FromMilliseconds(0.5));

        // Assert
        Assert.Equal(1, buildCountWhenDue);
        Assert.Equal(2, service.BuildCount);
    }

    [Fact]
    public void WhenOptionsChangeAfterTheServiceIsCreated_ThenTheServiceKeepsTheirFirstValues()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Page" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);

        // Act
        _options.MinimumGap = TimeSpan.FromHours(1);
        _options.Debounce = TimeSpan.Zero;
        page.Name = "After";
        _timeProvider.Advance(TimeSpan.FromMilliseconds(100));

        // Assert
        Assert.Equal(2, service.BuildCount);
    }

    [Fact]
    public async Task WhenAPropertyIsWrittenDuringABuild_ThenASecondBuildShowsIt()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Before" };
        var gatedPage = new NavigationTestNamedPage(_context) { Name = "Gated" };
        var root = CreateFolder(new() { ["A"] = page, ["B"] = gatedPage });
        var service = CreateService(root);
        service.GetTree(root);

        // The build reads the title of A, then blocks in the title of B.
        var (entered, gate) = BlockNextTitleRead(gatedPage);
        page.Name = "First";
        var build = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(AdvancePastNextBuild);
        await entered.WaitAsync(TestTimeouts.Default);

        // Act
        page.Name = "Second";
        gate.SetResult();
        await build.WaitAsync(TestTimeouts.Default);
        var first = service.GetTree(root);
        AdvancePastNextBuild();

        // Assert
        Assert.Equal("First", first.Items[0].Item.Title);
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(root) != first);
        Assert.Equal("Second", service.GetTree(root).Items[0].Item.Title);
    }

    [Fact]
    public async Task WhenTheStructureChangesDuringABuild_ThenItsTreeIsPublishedAndTheNextBuildShowsTheChange()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Before" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        var before = service.GetTree(root);

        var (entered, gate) = BlockNextTitleRead(page);
        page.Name = "After";
        var build = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(AdvancePastNextBuild);
        await entered.WaitAsync(TestTimeouts.Default);

        // Act
        root.Children = new Dictionary<string, IInterceptorSubject>(root.Children) { ["Added.md"] = new NavigationTestPage(_context) };
        gate.SetResult();
        await build.WaitAsync(TestTimeouts.Default);
        var afterTornBuild = service.GetTree(root);
        var buildCountAfterTornBuild = service.BuildCount;
        var publishCountAfterTornBuild = service.PublishCount;
        AdvancePastNextBuild();

        // Assert
        Assert.Equal(["/Page"], before.Items.Select(node => node.Item.Path));
        Assert.Equal("After", Assert.Single(afterTornBuild.Items).Item.Title);
        Assert.Equal(2, buildCountAfterTornBuild);
        Assert.Equal(2, publishCountAfterTornBuild);

        var tree = service.GetTree(root);
        Assert.Equal(["/Added.md", "/Page"], tree.Items.Select(node => node.Item.Path).Order());
        Assert.Equal("After", tree.Items.Single(node => node.Item.Path == "/Page").Item.Title);
        Assert.Equal(3, service.BuildCount);
        Assert.Equal(3, service.PublishCount);
    }

    [Fact]
    public async Task WhenOnlyATitleChanges_ThenTheGraphIsNotWalkedAgain()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Agent" };
        var root = CreateFolder(new() { ["Agent"] = page, ["Device"] = new NavigationTestDevice(_context) });
        var service = CreateService(root);
        var before = service.GetTree(root);
        var structureBuildCount = service.StructureBuildCount;

        // Act
        page.Name = "Renamed";
        AdvancePastNextBuild();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(root) != before);
        Assert.Equal(1, structureBuildCount);
        Assert.Equal(1, service.StructureBuildCount);
        Assert.Equal(2, service.BuildCount);
        Assert.Equal("Renamed", Assert.Single(service.GetTree(root).Items).Item.Title);
    }

    [Fact]
    public async Task WhenALocationChangesToTheTopBar_ThenSidebarFlagsAndTopBarFollowWithoutWalkingTheGraph()
    {
        // Arrange
        var page = new NavigationTestPage(_context);
        var property = AddMetadata(page, """{ "location": "NavBar" }""");
        var root = CreateFolder(new() { ["Docs"] = CreateFolder(new() { ["Page.md"] = page }) });
        var service = CreateService(root);
        var before = service.GetTree(root);
        var structureBuildCount = service.StructureBuildCount;

        // Act
        property.SetValue(ParseMetadata("""{ "location": "AppBar" }"""));
        AdvancePastNextBuild();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(root) != before);
        var after = service.GetTree(root);
        Assert.Equal(structureBuildCount, service.StructureBuildCount);
        Assert.True(Assert.Single(before.Items).Item.HasNavigationBarPages);
        Assert.Empty(before.AppBarItems);
        var docs = Assert.Single(after.Items);
        Assert.True(docs.Item.IsFolder);
        Assert.False(docs.Item.HasNavigationBarPages);
        Assert.Equal(NavigationLocation.AppBar, Assert.Single(docs.Children).Item.Location);
        Assert.Same(page, Assert.Single(after.AppBarItems).Subject);
    }

    [Fact]
    public async Task WhenChildOrderChanges_ThenNodesAreReorderedWithoutWalkingTheGraph()
    {
        // Arrange
        var folder = CreateFolder(new()
        {
            ["a.md"] = new NavigationTestPage(_context),
            ["b.md"] = new NavigationTestPage(_context)
        });
        var root = CreateFolder(new() { ["Docs"] = folder });
        var service = CreateService(root);
        var before = service.GetTree(root);
        var structureBuildCount = service.StructureBuildCount;

        // Act
        folder.ChildOrder = ["b.md", "a.md"];
        AdvancePastNextBuild();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(root) != before);
        var children = Assert.Single(service.GetTree(root).Items).Children;
        Assert.Equal(structureBuildCount, service.StructureBuildCount);
        Assert.Equal(["/Docs/b.md", "/Docs/a.md"], children.Select(node => node.Item.Path));
        Assert.Same(Assert.Single(before.Items).Children[0], children[1]);
    }

    [Fact]
    public async Task WhenABuildOverlapsAStructureChange_ThenTheStructureIsWalkedAgainNextTime()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Before" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);

        // The build of the title change keeps the structure and blocks in the title of the page.
        var (entered, gate) = BlockNextTitleRead(page);
        page.Name = "After";
        var build = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(AdvancePastNextBuild);
        await entered.WaitAsync(TestTimeouts.Default);
        var structureBuildCountInTheBuild = service.StructureBuildCount;

        // Act
        root.Children = new Dictionary<string, IInterceptorSubject>(root.Children) { ["Added.md"] = new NavigationTestPage(_context) };
        gate.SetResult();
        await build.WaitAsync(TestTimeouts.Default);
        AdvancePastNextBuild();
        var tree = service.GetTree(root);
        var structureBuildCount = service.StructureBuildCount;
        page.Name = "Again";
        AdvancePastNextBuild();

        // Assert
        Assert.Equal(1, structureBuildCountInTheBuild);
        Assert.Equal(2, structureBuildCount);
        Assert.Equal(["/Added.md", "/Page"], tree.Items.Select(node => node.Item.Path).Order());
        Assert.Equal("After", tree.Items.Single(node => node.Item.Path == "/Page").Item.Title);

        // The build that follows keeps the structure walked after the change.
        Assert.Equal(4, service.BuildCount);
        Assert.Equal(2, service.StructureBuildCount);
    }

    [Fact]
    public void WhenTheStructureChangesDuringEveryBuild_ThenEveryBuildPublishesAndTheTreeSettlesOnceTheChangesStop()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Before" };
        var other = CreateFolder(new());
        var root = CreateFolder(new() { ["Page"] = page, ["Other"] = other });
        var service = CreateService(root);
        service.GetTree(root);
        page.TitleRead = () => AttachPage(other);
        var publishCounts = new List<int>();

        // Act
        page.Name = "After";
        for (var index = 0; index < 6; index++)
        {
            AdvancePastNextBuild();
            publishCounts.Add(service.PublishCount);
        }

        page.TitleRead = null;
        AdvancePastNextBuild();

        // Assert
        Assert.Equal(8, service.BuildCount);
        Assert.Equal([2, 3, 4, 5, 6, 7], publishCounts);
        Assert.Equal(8, service.PublishCount);
        var otherNode = service.GetTree(root).Items.Single(node => node.Item.Path == "/Other");
        Assert.Equal(other.Children.Count, otherNode.Children.Length);
    }

    [Fact]
    public async Task WhenAStructureChangeDuringABuildIsNotSignaledOtherwise_ThenTheNextBuildStillShowsIt()
    {
        // Arrange
        // A path resolver that is not a lifecycle handler of the graph never bumps PathsVersion, and a property added at
        // run time on another thread is not a write to a property the build read, so only the build's own check of the
        // structure version notices the change.
        var context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithReadPropertyRecorder()
            .WithRegistry();
        var other = new NavigationTestFolder(context);
        var page = new NavigationTestNamedPage(context) { Name = "Page" };
        var root = new NavigationTestFolder(context)
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Page"] = page, ["Other"] = other }
        };
        var pathResolver = new SubjectPathResolver(context, () => root);
        var service = _service = new NavigationTreeService(_componentRegistry, pathResolver, _timeProvider, _options, _logger);
        service.GetTree(root);

        var (entered, gate) = BlockNextTitleRead(page);
        page.Name = "After";
        var build = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(AdvancePastNextBuild);
        await entered.WaitAsync(TestTimeouts.Default);

        // Act
        var addedPage = new NavigationTestPage(context);
        other.TryGetRegisteredSubject()!.AddProperty("Added", typeof(NavigationTestPage), _ => addedPage, null);
        gate.SetResult();
        await build.WaitAsync(TestTimeouts.Default);
        var tornTree = service.GetTree(root);
        AdvancePastNextBuild();

        // Assert
        Assert.Equal(["/Page"], tornTree.Items.Select(node => node.Item.Path));
        Assert.Equal(3, service.BuildCount);
        Assert.Equal(["/Other", "/Page"], service.GetTree(root).Items.Select(node => node.Item.Path).Order());
    }

    [Fact]
    public void WhenTheFirstBuildOverlapsAStructureChange_ThenGetTreeReturnsItsTreeAndTheNextBuildPublishesTheChange()
    {
        // Arrange
        var other = CreateFolder(new());
        var page = new NavigationTestNamedPage(_context) { Name = "Page" };
        page.TitleRead = () =>
        {
            page.TitleRead = null;
            AttachPage(other);
        };
        var root = CreateFolder(new() { ["Page"] = page, ["Other"] = other });
        var service = CreateService(root);

        // Act
        var first = service.GetTree(root);
        var publishCountAfterFirstBuild = service.PublishCount;
        AdvancePastNextBuild();

        // Assert
        Assert.Same(root, first.Root);
        Assert.Equal(["/Page"], first.Items.Select(node => node.Item.Path));
        Assert.Equal(1, publishCountAfterFirstBuild);
        Assert.Equal(2, service.BuildCount);
        Assert.Equal(2, service.PublishCount);
        Assert.Equal(["/Other", "/Page"], service.GetTree(root).Items.Select(node => node.Item.Path).Order());
    }

    [Fact]
    public void WhenATitleGetterThrows_ThenTheEntryShowsItsDefaultTitleUntilAReadPropertyChanges()
    {
        // Arrange
        var broken = new NavigationTestNamedPage(_context)
        {
            Name = "Real",
            TitleRead = () => throw new InvalidOperationException("The title cannot be read.")
        };
        var sibling = new NavigationTestNamedPage(_context) { Name = "Sibling" };
        var topBarPage = new NavigationTestTopBarPage(_context);
        var root = CreateFolder(new() { ["broken-page"] = broken, ["Sibling"] = sibling, ["Top"] = topBarPage });
        var service = CreateService(root);

        // Act
        var tree = service.GetTree(root);
        sibling.Name = "Renamed";
        AdvancePastNextBuild();
        var siblingRenamed = service.GetTree(root);
        broken.TitleRead = null;
        broken.Name = "Healed";
        AdvancePastNextBuild();
        var healed = service.GetTree(root);

        // Assert
        Assert.Equal("Broken Page", GetNode(tree, "/broken-page").Item.Title);
        Assert.Equal("Sibling", GetNode(tree, "/Sibling").Item.Title);
        Assert.Same(topBarPage, Assert.Single(tree.AppBarItems).Subject);

        Assert.Equal("Broken Page", GetNode(siblingRenamed, "/broken-page").Item.Title);
        Assert.Equal("Renamed", GetNode(siblingRenamed, "/Sibling").Item.Title);
        Assert.Equal(1, _logger.WarningCount);
        Assert.Contains("/broken-page", _logger.LastWarning);
        Assert.Equal(0, _logger.ErrorCount);

        Assert.Equal("Healed", GetNode(healed, "/broken-page").Item.Title);
        Assert.True(siblingRenamed.AppBarItems == healed.AppBarItems);
    }

    [Fact]
    public void WhenPublishingThrows_ThenTheBuildIsRetriedWithBackOffAndPublishesAgain()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Before" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        var failure = new PublishFailure();
        GetTreeAndFollowPublishes(service, root, failure);
        _timeProvider.Advance(TimeSpan.FromSeconds(5));
        var backOff = TimeSpan.FromTicks(Math.Max(_options.MinimumGap.Ticks, _options.Debounce.Ticks));

        // Act & Assert
        failure.IsOn = true;
        page.Name = "After";
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, service.BuildCount);
        Assert.Equal(1, _logger.ErrorCount);

        AssertNextBuildAfter(backOff, expectedBuildCount: 3);
        AssertNextBuildAfter(backOff * 2, expectedBuildCount: 4);
        AssertNextBuildAfter(backOff * 4, expectedBuildCount: 5);
        Assert.Equal(4, _logger.ErrorCount);
        Assert.Equal(5, Volatile.Read(ref failure.WriteCount)); // the first tree and four failed writes
        Assert.Equal(1, service.PublishCount);

        failure.IsOn = false;
        AssertNextBuildAfter(backOff * 8, expectedBuildCount: 6);
        Assert.Equal(6, Volatile.Read(ref failure.WriteCount));
        Assert.Equal(2, service.PublishCount);
        Assert.Equal("After", Assert.Single(service.GetTree(root).Items).Item.Title);

        // A success resets the back-off.
        failure.IsOn = true;
        page.Name = "Again";
        AssertNextBuildAfter(backOff, expectedBuildCount: 7);
        AssertNextBuildAfter(backOff, expectedBuildCount: 8);
        Assert.Equal(6, _logger.ErrorCount);
        Assert.Equal(2, service.PublishCount);

        void AssertNextBuildAfter(TimeSpan delay, int expectedBuildCount)
        {
            _timeProvider.Advance(delay - TimeSpan.FromMilliseconds(1));
            Assert.Equal(expectedBuildCount - 1, service.BuildCount);
            _timeProvider.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal(expectedBuildCount, service.BuildCount);
        }
    }

    [Fact]
    public void WhenTheFirstPublishThrows_ThenGetTreeReturnsTheEmptyTreeAndTheBuildIsRetried()
    {
        // Arrange
        var root = CreateFolder(new() { ["Page"] = new NavigationTestNamedPage(_context) { Name = "Page" } });
        var service = CreateService(root);
        var failure = new PublishFailure { IsOn = true };

        // Act
        var first = GetTreeAndFollowPublishes(service, root, failure);
        failure.IsOn = false;
        _timeProvider.Advance(TimeSpan.FromTicks(Math.Max(_options.MinimumGap.Ticks, _options.Debounce.Ticks)));

        // Assert
        Assert.Same(NavigationTree.Empty, first);
        Assert.Equal(1, _logger.ErrorCount);
        Assert.Equal(2, service.BuildCount);
        Assert.Equal(1, service.PublishCount);
        Assert.Equal("Page", Assert.Single(service.GetTree(root).Items).Item.Title);
    }

    [Fact]
    public void WhenTheServiceIsDisposedWithABuildPending_ThenNoBuildRunsAfterwards()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Before" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);
        page.Name = "After";

        // Act
        service.Dispose();
        AdvancePastNextBuild();
        page.Name = "Again";
        _timeProvider.Advance(TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal(1, service.BuildCount);
        Assert.Equal(0, service.SubscriptionCount);
    }

    [Fact]
    public async Task WhenTheServiceIsDisposedDuringABuild_ThenNoBuildRunsAfterwards()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Before" };
        var gatedPage = new NavigationTestNamedPage(_context) { Name = "Gated" };
        var root = CreateFolder(new() { ["A"] = page, ["B"] = gatedPage });
        var service = CreateService(root);
        service.GetTree(root);

        var (entered, gate) = BlockNextTitleRead(gatedPage);
        page.Name = "First";
        var build = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(AdvancePastNextBuild);
        await entered.WaitAsync(TestTimeouts.Default);
        page.Name = "Second";

        // Act
        var dispose = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(service.Dispose);
        gate.SetResult();
        await Task.WhenAll(build, dispose).WaitAsync(TestTimeouts.Default);
        AdvancePastNextBuild();
        _timeProvider.Advance(TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal(2, service.BuildCount);
        Assert.Equal("First", service.GetTree(root).Items[0].Item.Title);
    }

    [Fact]
    public void WhenTheServiceIsDisposed_ThenGetTreeReturnsTheLastTree()
    {
        // Arrange
        var root = CreateFolder(new() { ["Page.md"] = new NavigationTestPage(_context) });
        var service = CreateService(root);
        var tree = service.GetTree(root);

        // Act
        service.Dispose();
        var sameRoot = service.GetTree(root);

        // Assert
        Assert.Same(tree, sameRoot);
        Assert.Throws<InvalidOperationException>(() => service.GetTree(CreateFolder(new())));
        Assert.Equal(1, service.BuildCount);
    }

    [Fact]
    public void WhenNothingChanges_ThenNothingIsBuilt()
    {
        // Arrange
        var root = CreateFolder(new() { ["Page.md"] = new NavigationTestPage(_context) });
        var service = CreateService(root);

        // Act
        service.GetTree(root);
        _timeProvider.Advance(TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal(1, service.BuildCount);
    }

    [Fact]
    public async Task WhenFourWritersChangeTheGraphConcurrently_ThenTheTreeConvergesToAFreshBuild()
    {
        // Arrange
        var sharedTopBarPage = new NavigationTestTopBarPage(_context);
        var folders = Enumerable.Range(0, 4).Select(_ => CreateFolder(new())).ToArray();
        var root = CreateFolder(folders
            .Select((folder, index) => (folder, index))
            .ToDictionary(entry => $"Folder{entry.index}", entry => (IInterceptorSubject)entry.folder));
        _root = root;
        var options = new NavigationTreeOptions
        {
            Debounce = TimeSpan.FromMilliseconds(2),
            MinimumGap = TimeSpan.Zero,
            MaximumDelay = TimeSpan.FromMilliseconds(10)
        };
        var service = _service = new NavigationTreeService(
            _componentRegistry, _pathResolver, TimeProvider.System, options, _logger);
        service.GetTree(root);
        var isWriting = true;

        // Act
        var writers = folders
            .Select((folder, index) => DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(
                () => WriteConcurrently(folder, sharedTopBarPage, seed: index), $"Navigation writer {index}"))
            .ToArray();
        var reader = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
        {
            while (Volatile.Read(ref isWriting))
            {
                service.GetTree(root);
            }
        }, "Navigation reader");

        await Task.WhenAll(writers).WaitAsync(TestTimeouts.Default);
        Volatile.Write(ref isWriting, false);
        await reader.WaitAsync(TestTimeouts.Default);

        // Assert
        var freshBuilder = new NavigationTreeBuilder(_componentRegistry, _pathResolver, NullLogger.Instance);
        var expected = Describe(freshBuilder.Build(
            root, NavigationTree.Empty, _pathResolver.PathsVersion, _context.GetService<ISubjectRegistry>().StructureVersion));
        await AsyncTestHelpers.WaitUntilAsync(
            () => Describe(service.GetTree(root)) == expected,
            () => $"Expected:\n{expected}\nActual:\n{Describe(service.GetTree(root))}");
        Assert.Equal(0, _logger.ErrorCount);
    }

    // Changes the folder in every way the navigation follows, and attaches and detaches a top bar page that other
    // writers attach to their folders too.
    private void WriteConcurrently(NavigationTestFolder folder, NavigationTestTopBarPage sharedTopBarPage, int seed)
    {
        const string sharedKey = "Shared";
        var random = new Random(seed);
        var namedPages = new List<NavigationTestNamedPage>();
        var metadataProperties = new Dictionary<string, RegisteredSubjectProperty>();
        var next = 0;
        for (var iteration = 0; iteration < 2000; iteration++)
        {
            var children = new Dictionary<string, IInterceptorSubject>(folder.Children);
            switch (random.Next(8))
            {
                case 0:
                    var page = new NavigationTestPage(_context);
                    var pageKey = $"page{next++}.md";
                    children[pageKey] = page;
                    folder.Children = children;
                    if (random.Next(2) == 0)
                    {
                        metadataProperties[pageKey] = AddMetadata(page, CreateRandomMetadata(random, next++));
                    }

                    break;
                case 1:
                    if (children.Count > 0)
                    {
                        var removedKey = children.Keys.ElementAt(random.Next(children.Count));
                        children.Remove(removedKey);
                        metadataProperties.Remove(removedKey);
                        folder.Children = children;
                    }

                    break;
                case 2:
                    children[$"device{next++}"] = CreateDeviceChain(_context, 3);
                    folder.Children = children;
                    break;
                case 3:
                    var namedPage = new NavigationTestNamedPage(_context) { Name = $"Named{next++}" };
                    namedPages.Add(namedPage);
                    children[$"folder{next++}"] = CreateFolder(new()
                    {
                        ["named"] = namedPage,
                        ["page.md"] = new NavigationTestPage(_context)
                    });
                    folder.Children = children;
                    break;
                case 4:
                    if (namedPages.Count > 0)
                    {
                        namedPages[random.Next(namedPages.Count)].Name = $"Renamed{next++}";
                    }

                    break;
                case 5:
                    folder.ChildOrder = [.. children.Keys.OrderBy(_ => random.Next())];
                    break;
                case 6:
                    if (metadataProperties.Count > 0)
                    {
                        var property = metadataProperties.Values.ElementAt(random.Next(metadataProperties.Count));
                        property.SetValue(ParseMetadata(CreateRandomMetadata(random, next++)));
                    }

                    break;
                default:
                    if (!children.Remove(sharedKey))
                    {
                        children[sharedKey] = sharedTopBarPage;
                    }

                    folder.Children = children;
                    break;
            }
        }
    }

    private static string CreateRandomMetadata(Random random, int number)
        => random.Next(3) switch
        {
            0 => $$"""{ "navTitle": "Title{{number}}" }""",
            1 => $$"""{ "navTitle": "Title{{number}}", "location": "AppBar", "alignment": "Right" }""",
            _ => """{ "location": "NavBar", "icon": "Lightbulb" }"""
        };

    // Every value the tree shows, without its instances.
    private static string Describe(NavigationTree tree)
    {
        var builder = new StringBuilder();
        DescribeNodes(builder, tree.Items, depth: 0);
        builder.AppendLine("Top bar:");
        foreach (var item in tree.AppBarItems)
        {
            DescribeItem(builder, item, depth: 1);
        }

        return builder.ToString();

        static void DescribeNodes(StringBuilder builder, ImmutableArray<NavigationNode> nodes, int depth)
        {
            foreach (var node in nodes)
            {
                DescribeItem(builder, node.Item, depth);
                DescribeNodes(builder, node.Children, depth + 1);
            }
        }

        static void DescribeItem(StringBuilder builder, NavigationItem item, int depth)
            => builder.Append(' ', depth * 2).AppendLine(
                $"{item.Path} {item.Title} {item.Icon} {item.IsPage} {item.IsFolder} {item.HasNavigationBarPages} " +
                $"{item.Location} {item.Alignment}");
    }

    [Theory]
    [InlineData(0, 100, 2000)]
    [InlineData(-1, 100, 2000)]
    [InlineData(60_001, 100, 2000)]
    [InlineData(50, -1, 2000)]
    [InlineData(50, 60_001, 2000)]
    [InlineData(50, 100, -1)]
    [InlineData(50, 100, 600_001)]
    public void WhenATimeOptionIsOutOfRange_ThenTheConstructorThrows(int debounce, int minimumGap, int maximumDelay)
    {
        // Arrange
        var options = new NavigationTreeOptions
        {
            Debounce = TimeSpan.FromMilliseconds(debounce),
            MinimumGap = TimeSpan.FromMilliseconds(minimumGap),
            MaximumDelay = TimeSpan.FromMilliseconds(maximumDelay)
        };

        // Act & Assert
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new NavigationTreeService(_componentRegistry, _pathResolver, _timeProvider, options));
    }

    private static NavigationNode GetNode(NavigationTree tree, string path)
        => tree.Items.Single(node => node.Item.Path == path);

    // A fake clock on which a build can take time without moving the timers: an Advance in a timer callback does not
    // move the clock reliably.
    private sealed class BuildTimeProvider : FakeTimeProvider
    {
        private long _spentTicks;

        public void SpendDuringBuild(TimeSpan duration) => Interlocked.Add(ref _spentTicks, duration.Ticks);

        public override long GetTimestamp()
            => base.GetTimestamp() + Volatile.Read(ref _spentTicks) * TimestampFrequency / TimeSpan.TicksPerSecond;
    }

    private sealed class PublishFailure
    {
        public volatile bool IsOn;
        public int WriteCount;
        public IDisposable? Subscription;
    }

    private sealed class CountingLogger : ILogger<NavigationTreeService>
    {
        private int _errorCount;
        private int _warningCount;
        private int _debugCount;

        public int ErrorCount => Volatile.Read(ref _errorCount);

        public int WarningCount => Volatile.Read(ref _warningCount);

        public int DebugCount => Volatile.Read(ref _debugCount);

        public string? LastWarning { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
            {
                Interlocked.Increment(ref _errorCount);
            }
            else if (logLevel == LogLevel.Warning)
            {
                Interlocked.Increment(ref _warningCount);
                LastWarning = formatter(state, exception);
            }
            else if (logLevel == LogLevel.Debug)
            {
                Interlocked.Increment(ref _debugCount);
            }
        }
    }
}
