using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Components.Abstractions.Pages;
using HomeBlaze.Host.Services.Navigation;
using HomeBlaze.Host.Services.Tests.Navigation.Models;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.Logging;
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
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly NavigationTreeOptions _options = new();
    private readonly ErrorCountingLogger _logger = new();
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

    private NavigationTestFolder CreateFolder(Dictionary<string, IInterceptorSubject> children)
        => new(_context) { Children = children };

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
    public async Task WhenRootIsReplaced_ThenTreeOfTheNewRootIsBuiltAndOldSubscriptionsAreReleased()
    {
        // Arrange
        var oldPage = new NavigationTestNamedPage(_context) { Name = "Old" };
        var oldRoot = CreateFolder(new() { ["Old"] = oldPage });
        var service = CreateService(oldRoot);
        var oldTree = service.GetTree(oldRoot);

        var newRoot = CreateFolder(new() { ["New"] = new NavigationTestNamedPage(_context) { Name = "New" } });
        _root = newRoot;

        // Act
        var newTree = service.GetTree(newRoot);
        oldPage.Name = "Renamed";
        AdvancePastNextBuild();

        // Assert
        Assert.Same(oldRoot, oldTree.Root);
        Assert.Same(newRoot, newTree.Root);
        Assert.Equal("New", Assert.Single(newTree.Items).Item.Title);
        Assert.Equal(2, service.BuildCount);
        Assert.Same(newTree, service.GetTree(newRoot));

        // A change in the new graph is still followed.
        ((NavigationTestNamedPage)newRoot.Children["New"]).Name = "Renamed";
        AdvancePastNextBuild();
        await AsyncTestHelpers.WaitUntilAsync(() => service.GetTree(newRoot) != newTree);
        Assert.Equal("Renamed", Assert.Single(service.GetTree(newRoot).Items).Item.Title);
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

        var property = Assert.Single(reader.Properties.Distinct());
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
            _timeProvider.Advance(TimeSpan.FromMilliseconds(5));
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
        var buildCounts = new List<int>();

        // Act
        for (var index = 0; index < 15; index++)
        {
            page.Name = $"Page{index}";
            _timeProvider.Advance(TimeSpan.FromMilliseconds(200));
            buildCounts.Add(service.BuildCount);
        }

        // Assert
        Assert.Equal(1, buildCounts[8]); // 1.8 s after the first change
        Assert.Equal(2, buildCounts[9]); // 2 s after the first change
    }

    [Fact]
    public void WhenTwoChangesAreLessThanTheMinimumGapApart_ThenTheSecondBuildWaitsForTheGap()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Page" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);
        _timeProvider.Advance(TimeSpan.FromSeconds(5));

        page.Name = "First";
        _timeProvider.Advance(_options.Debounce);
        Assert.Equal(2, service.BuildCount);

        // Act
        _timeProvider.Advance(TimeSpan.FromMilliseconds(250));
        page.Name = "Second";
        _timeProvider.Advance(TimeSpan.FromMilliseconds(749));
        var buildCountBeforeTheGap = service.BuildCount;
        _timeProvider.Advance(TimeSpan.FromMilliseconds(1));

        // Assert
        Assert.Equal(2, buildCountBeforeTheGap);
        Assert.Equal(3, service.BuildCount);
        Assert.Equal("Second", Assert.Single(service.GetTree(root).Items).Item.Title);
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
    public async Task WhenTheStructureChangesDuringABuild_ThenTheBuildIsRepeatedAndAnotherBuildFollows()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Before" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        service.GetTree(root);

        var (entered, gate) = BlockNextTitleRead(page);
        page.Name = "After";
        var build = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(AdvancePastNextBuild);
        await entered.WaitAsync(TestTimeouts.Default);

        // Act
        root.Children = new Dictionary<string, IInterceptorSubject>(root.Children) { ["Added.md"] = new NavigationTestPage(_context) };
        gate.SetResult();
        await build.WaitAsync(TestTimeouts.Default);
        var tree = service.GetTree(root);
        var buildCount = service.BuildCount;
        AdvancePastNextBuild();

        // Assert
        Assert.Equal(["/Added.md", "/Page"], tree.Items.Select(node => node.Item.Path).Order());
        Assert.Equal("After", tree.Items.Single(node => node.Item.Path == "/Page").Item.Title);
        Assert.Equal(3, buildCount);
        await AsyncTestHelpers.WaitUntilAsync(() => service.BuildCount == 4);
        Assert.Same(tree, service.GetTree(root));
    }

    [Fact]
    public void WhenATitleGetterThrows_ThenThePreviousTreeStaysAndTheBuildIsRetriedWithBackOff()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Before" };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);
        var before = service.GetTree(root);
        _timeProvider.Advance(TimeSpan.FromSeconds(5));

        // Act & Assert
        page.TitleRead = () => throw new InvalidOperationException("The title cannot be read.");
        page.Name = "After";
        _timeProvider.Advance(_options.Debounce);
        Assert.Equal(2, service.BuildCount);
        Assert.Equal(1, _logger.ErrorCount);

        AssertNextBuildAfter(TimeSpan.FromSeconds(1), expectedBuildCount: 3);
        AssertNextBuildAfter(TimeSpan.FromSeconds(2), expectedBuildCount: 4);
        AssertNextBuildAfter(TimeSpan.FromSeconds(4), expectedBuildCount: 5);
        Assert.Equal(4, _logger.ErrorCount);
        Assert.Same(before, service.GetTree(root));
        Assert.Equal(1, service.PublishCount);

        page.TitleRead = null;
        AssertNextBuildAfter(TimeSpan.FromSeconds(8), expectedBuildCount: 6);
        Assert.Equal("After", Assert.Single(service.GetTree(root).Items).Item.Title);

        // A success resets the back-off.
        page.TitleRead = () => throw new InvalidOperationException("The title cannot be read.");
        page.Name = "Again";
        AssertNextBuildAfter(TimeSpan.FromSeconds(1), expectedBuildCount: 7);
        AssertNextBuildAfter(TimeSpan.FromSeconds(1), expectedBuildCount: 8);
        Assert.Equal(6, _logger.ErrorCount);
        Assert.Equal("After", Assert.Single(service.GetTree(root).Items).Item.Title);

        void AssertNextBuildAfter(TimeSpan delay, int expectedBuildCount)
        {
            _timeProvider.Advance(delay - TimeSpan.FromMilliseconds(1));
            Assert.Equal(expectedBuildCount - 1, service.BuildCount);
            _timeProvider.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal(expectedBuildCount, service.BuildCount);
        }
    }

    [Fact]
    public void WhenTheFirstBuildOfARootThrows_ThenThePreviousTreeIsReturnedAndTheBuildIsRetried()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context)
        {
            Name = "Page",
            TitleRead = () => throw new InvalidOperationException("The title cannot be read.")
        };
        var root = CreateFolder(new() { ["Page"] = page });
        var service = CreateService(root);

        // Act
        var first = service.GetTree(root);
        var second = service.GetTree(root);
        page.TitleRead = null;
        _timeProvider.Advance(_options.MinimumGap);

        // Assert
        Assert.Same(NavigationTree.Empty, first);
        Assert.Same(NavigationTree.Empty, second);
        Assert.Equal(1, _logger.ErrorCount);
        Assert.Equal(2, service.BuildCount);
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
        var otherRoot = service.GetTree(CreateFolder(new()));

        // Assert
        Assert.Same(tree, sameRoot);
        Assert.Same(tree, otherRoot);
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

    [Theory]
    [InlineData(0, 1000, 2000)]
    [InlineData(-1, 1000, 2000)]
    [InlineData(250, -1, 2000)]
    [InlineData(250, 1000, -1)]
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

    private sealed class RecordingTarget : IReadPropertyRecorderTarget
    {
        public List<PropertyReference> Properties { get; } = [];

        public void OnRead(PropertyReference property) => Properties.Add(property);
    }

    private sealed class ErrorCountingLogger : ILogger<NavigationTreeService>
    {
        private int _errorCount;

        public int ErrorCount => Volatile.Read(ref _errorCount);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Error)
            {
                Interlocked.Increment(ref _errorCount);
            }
        }
    }
}
