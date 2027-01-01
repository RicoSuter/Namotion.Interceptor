using HomeBlaze.Abstractions;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Virtual.Dictionaries;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Tests.Testing;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Virtual.Tests.Dictionaries;

public class VirtualDictionaryPropertyTests
{
    private readonly VirtualTestGraph _graph = new();
    private readonly VirtualRuntime _runtime;
    private readonly JsonEntryTestSubject _device;
    private readonly VirtualDictionaryProperty _dictionary;

    public VirtualDictionaryPropertyTests()
    {
        _runtime = new VirtualRuntime(_graph.Resolver, _graph.Permissions, NullLogger.Instance);
        _device = new JsonEntryTestSubject(
            new Dictionary<string, VirtualProperty> { ["Offset"] = Expression("5") },
            _runtime,
            new VirtualEntryRules("test subject", [], []));
        _graph.Add("Device", _device);
        _dictionary = new VirtualDictionaryProperty(_device.TryGetRegisteredSubject()!, "Channels", []);
    }

    [Fact]
    public void WhenThePropertyIsAdded_ThenItHasNoSetter()
    {
        // Act
        var property = _device.TryGetRegisteredSubject()!.TryGetProperty("Channels");

        // Assert
        Assert.NotNull(property);
        Assert.False(property.HasSetter);
    }

    [Fact]
    public void WhenChildrenAreAssigned_ThenTheirPathsResolveAndTheirEntriesExist()
    {
        // Arrange
        var first = Node("1");
        var second = Node("15");

        // Act
        _dictionary.Assign(Children(first, second));

        // Assert
        Assert.Equal(40m, _graph.Read("/Device/Channels[1]/Snr"));
        Assert.Equal(40m, _graph.Read("/Device/Channels[15]/Snr"));
        Assert.Equal("/Device/Channels[1]", _graph.Resolver.GetPath(first, PathStyle.Canonical));
    }

    [Fact]
    public void WhenAChildIsRemoved_ThenItIsDetachedAndTheOthersKeepTheirIdentity()
    {
        // Arrange
        var kept = Node("1");
        var removed = Node("15");
        _dictionary.Assign(Children(kept, removed));

        // Act
        _dictionary.Assign(Children(kept));

        // Assert
        var registry = _graph.Context.GetService<ISubjectRegistry>();
        Assert.DoesNotContain(removed, registry.KnownSubjects.Keys);
        Assert.Null(_graph.Resolver.GetPath(removed, PathStyle.Canonical));
        Assert.Equal("/Device/Channels[1]", _graph.Resolver.GetPath(kept, PathStyle.Canonical));
        Assert.Same(kept, _graph.Resolver.ResolveSubject("/Device/Channels[1]", PathStyle.Canonical, _graph.Root, FixedPermissions.Unrestricted));
    }

    [Fact]
    public void WhenAChildIsAdded_ThenTheExistingChildIsNotAttachedAgain()
    {
        // Arrange
        var existing = Node("1");
        _dictionary.Assign(Children(existing));
        var attached = new List<IInterceptorSubject>();
        var lifecycle = _graph.Context.GetService<LifecycleInterceptor>();
        lifecycle.SubjectAttached += change => { lock (attached) { attached.Add(change.Subject); } };
        var added = Node("7");

        // Act
        _dictionary.Assign(Children(existing, added));

        // Assert
        Assert.Contains(added, attached);
        Assert.DoesNotContain(existing, attached);
    }

    [Fact]
    public void WhenRelativePathsAreRead_ThenDotDotFromAChildIsTheSubjectThatHoldsTheDictionary()
    {
        // Arrange
        var child = new VirtualNode("1", new Dictionary<string, VirtualProperty> { ["Shifted"] = Expression("../Offset") }, "Channels[*]", [], _runtime);

        // Act
        _dictionary.Assign(Children(child));

        // Assert
        Assert.Equal(5m, _graph.Read("/Device/Channels[1]/Shifted"));
    }

    [Fact]
    public void WhenAChildAttachesWithoutARegistry_ThenItLogsNoErrorAndMaterializesOnItsNextAttach()
    {
        // Arrange
        var logger = new RecordingLogger();
        var child = new VirtualNode("1", new Dictionary<string, VirtualProperty> { ["Snr"] = Expression("40") }, "Channels[*]", [], _runtime with { Logger = logger });
        var root = new TestRoot(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithLifecycle());
        root.Children = new Dictionary<string, IInterceptorSubject> { ["1"] = child };
        root.Children = new Dictionary<string, IInterceptorSubject>();

        // Act
        _dictionary.Assign(Children(child));

        // Assert
        Assert.Empty(logger.Errors);
        Assert.Equal(40m, _graph.Read("/Device/Channels[1]/Snr"));
    }

    private VirtualNode Node(string key) =>
        new(key, new Dictionary<string, VirtualProperty> { ["Snr"] = Expression("40") }, "Channels[*]", [], _runtime);

    private static IReadOnlyDictionary<string, VirtualNode> Children(params VirtualNode[] nodes) =>
        nodes.ToDictionary(node => node.Title, StringComparer.Ordinal);

    private static VirtualProperty Expression(string text) => new() { Expression = text, DataType = VirtualDataType.Number };
}
