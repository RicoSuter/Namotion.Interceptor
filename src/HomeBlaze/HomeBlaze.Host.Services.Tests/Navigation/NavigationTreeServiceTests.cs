using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Host.Services.Navigation;
using HomeBlaze.Host.Services.Tests.Navigation.Models;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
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
        _service = new NavigationTreeService(_componentRegistry, _pathResolver, _timeProvider, _options);
        return _service;
    }

    // Past the debounce and the minimum gap after the last build, so that a pending build runs.
    private void AdvancePastNextBuild() => _timeProvider.Advance(_options.MinimumGap + _options.Debounce);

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

    private sealed class RecordingTarget : IReadPropertyRecorderTarget
    {
        public List<PropertyReference> Properties { get; } = [];

        public void OnRead(PropertyReference property) => Properties.Add(property);
    }
}
