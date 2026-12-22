using HomeBlaze.Services.Tests.Models;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;

namespace HomeBlaze.Services.Tests;

/// <summary>
/// Base class for SubjectPathResolver tests providing common setup.
/// </summary>
public abstract class SubjectPathResolverTestBase
{
    protected readonly IInterceptorSubjectContext Context;
    protected readonly SubjectPathResolver Resolver;
    protected readonly RootManager RootManager;

    protected SubjectPathResolverTestBase()
    {
        var typeProvider = new TypeProvider();
        var typeRegistry = new SubjectTypeRegistry(typeProvider);

        var services = new ServiceCollection();
        var serviceProvider = services.BuildServiceProvider();

        var serializer = new ConfigurableSubjectSerializer(typeProvider, serviceProvider);

        Context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry();

        // The resolver reads the root lazily, so it can be built before the manager that owns it.
        RootManager? rootManager = null;
        Resolver = new SubjectPathResolver(Context, () => rootManager!.Root);
        RootManager = rootManager = new RootManager(typeRegistry, serializer, Context, Resolver, new HomeBlaze.Services.Messaging.EventBus(), null);

        Context.WithService(() => RootManager);
    }

    // A cycle moved under another parent: the root held the cycle entry, which holds the shared subject, which holds the
    // cycle entry; then the root holds the shared subject and releases the cycle entry, so that each is the first parent
    // of the other. The cycle entry also holds the leaf.
    protected (TestContainer CycleEntry, TestContainer SharedInCycle, TestContainer Leaf, TestContainer Root) CreateCycleMovedUnderAnotherParent()
    {
        var cycleEntry = new TestContainer(Context) { Name = "CycleEntry" };
        var sharedInCycle = new TestContainer(Context) { Name = "SharedInCycle" };
        var leaf = new TestContainer(Context) { Name = "Leaf" };
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;
        root.Child = cycleEntry;
        cycleEntry.Child = sharedInCycle;
        cycleEntry.Children = new Dictionary<string, TestContainer> { ["Leaf"] = leaf };
        sharedInCycle.Child = cycleEntry;
        root.Children = new Dictionary<string, TestContainer> { ["B"] = sharedInCycle };
        root.Child = null;
        return (cycleEntry, sharedInCycle, leaf, root);
    }
}
