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

    // The deeper parent of the shared subject is its first one: root.Child = intermediate and intermediate.Child = shared
    // are set before root.Children[Short] = shared.
    protected (TestContainer Shared, TestContainer Leaf, TestContainer Intermediate, TestContainer Root) CreateSharedSubjectHeldDeeperFirst()
    {
        var shared = new TestContainer(Context) { Name = "Shared" };
        var leaf = new TestContainer(Context) { Name = "Leaf" };
        var intermediate = new TestContainer(Context) { Name = "Intermediate" };
        var root = new TestContainer(Context) { Name = "Root" };
        RootManager.Root = root;
        root.Child = intermediate;
        intermediate.Child = shared;
        root.Children = new Dictionary<string, TestContainer> { ["Short"] = shared };
        shared.Child = leaf;
        return (shared, leaf, intermediate, root);
    }

    // Without a root, the leaf has no path: the first parent of its ancestor is in a cycle with it. The top, which is not
    // the root, holds the ancestor as its second parent, so that a root set to the top gives the leaf a path.
    protected (TestContainer Leaf, TestContainer Top) CreateCycleAboveTheFirstParentOfAnAncestor()
    {
        var leaf = new TestContainer(Context) { Name = "Leaf" };
        var ancestor = new TestContainer(Context) { Name = "Ancestor" };
        var cycle = new TestContainer(Context) { Name = "Cycle", Child = ancestor };
        ancestor.Children = new Dictionary<string, TestContainer> { ["Cycle"] = cycle, ["Leaf"] = leaf };
        var top = new TestContainer(Context) { Name = "Top", Children = new Dictionary<string, TestContainer> { ["A"] = ancestor } };
        return (leaf, top);
    }
}
