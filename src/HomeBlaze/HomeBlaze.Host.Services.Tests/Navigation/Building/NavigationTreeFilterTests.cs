using System.Collections.Immutable;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.Pages;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Host.Services.Navigation;
using HomeBlaze.Host.Services.Navigation.Building;
using HomeBlaze.Host.Services.Tests.Navigation.Models;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Recorder;
using Xunit;

namespace HomeBlaze.Host.Services.Tests.Navigation.Building;

/// <summary>What a viewer is shown of the shared tree.</summary>
public class NavigationTreeFilterTests
{
    private readonly IInterceptorSubjectContext _context;
    private readonly SubjectComponentRegistry _componentRegistry;
    private readonly TestUserPermissions _viewer = new();

    public NavigationTreeFilterTests()
    {
        _context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithReadPropertyRecorder();

        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(NavigationTreeFilterTests).Assembly);
        _componentRegistry = new SubjectComponentRegistry(typeProvider);
    }

    private NavigationTree BuildShared(IInterceptorSubject root, NavigationTree? previous = null)
        => new NavigationTreeBuilder(_componentRegistry, new SubjectPathResolver(_context, () => root), NullLogger.Instance)
            .Build(root, previous ?? NavigationTree.Empty, pathsVersion: 0, _context.GetService<ISubjectRegistry>().StructureVersion);

    // Without the shared tree of the previous one, so that the tree is always built again.
    private NavigationTree Filter(NavigationTree tree, NavigationTree? previous = null)
        => NavigationTreeFilter.Filter(
            tree, FilteredNavigationTree.Empty with { Tree = previous ?? NavigationTree.Empty }, _viewer, FailOnFailedCheck).Tree;

    private static void FailOnFailedCheck(IInterceptorSubject subject, Exception exception)
        => Assert.Fail($"The check of a subject threw: {exception}");

    private NavigationTestFolder CreateFolder(Dictionary<string, IInterceptorSubject> children)
        => new(_context) { Children = children };

    private NavigationTestPage CreatePage() => new(_context);

    private NavigationTestTopBarPage CreateTopBarPage() => new(_context);

    private static NavigationNode GetNode(ImmutableArray<NavigationNode> nodes, string path)
        => nodes.Single(node => node.Item.Path == path);

    // The path of every node at each of its places, indented by its depth.
    private static string[] Describe(ImmutableArray<NavigationNode> nodes)
        => nodes.SelectMany(node => Describe(node.Children).Select(line => "  " + line).Prepend(node.Item.Path)).ToArray();

    [Fact]
    public void WhenAPageIsNotReadable_ThenItIsLeftOutAndItsSiblingStays()
    {
        // Arrange
        var secret = CreatePage();
        var root = CreateFolder(new() { ["Docs"] = CreateFolder(new() { ["Open.md"] = CreatePage(), ["Secret.md"] = secret }) });
        var tree = BuildShared(root);
        _viewer.NotReadable.Add(secret);

        // Act
        var filtered = Filter(tree);

        // Assert
        Assert.Equal(["/Docs", "  /Docs/Open.md", "  /Docs/Secret.md"], Describe(tree.Items));
        Assert.Equal(["/Docs", "  /Docs/Open.md"], Describe(filtered.Items));
    }

    [Fact]
    public void WhenAFolderHasOnlyUnreadablePages_ThenTheFolderIsLeftOut()
    {
        // Arrange
        var secret = CreatePage();
        var topBarSecret = CreateTopBarPage();
        var root = CreateFolder(new()
        {
            ["Docs"] = CreateFolder(new() { ["Secret.md"] = secret, ["TopBar.md"] = topBarSecret }),
            ["Page.md"] = CreatePage()
        });
        _viewer.NotReadable.UnionWith([secret, topBarSecret]);

        // Act
        var filtered = Filter(BuildShared(root));

        // Assert
        Assert.Equal(["/Page.md"], Describe(filtered.Items));
        Assert.Empty(filtered.AppBarItems);
    }

    [Fact]
    public void WhenAPageHasOnlyUnreadablePagesBelow_ThenItIsShownAsAPageWithoutPagesBelow()
    {
        // Arrange
        var secret = CreatePage();
        var page = new NavigationTestTopBarFolderPage(_context) { PageLocation = NavigationLocation.NavBar, Children = new() { ["Secret.md"] = secret } };
        var root = CreateFolder(new() { ["Page"] = page });
        var tree = BuildShared(root);
        _viewer.NotReadable.Add(secret);

        // Act
        var filtered = Filter(tree);

        // Assert
        Assert.True(Assert.Single(tree.Items).Item is { IsFolder: true, HasNavigationBarPages: true });
        var node = Assert.Single(filtered.Items);
        Assert.Same(page, node.Item.Subject);
        Assert.True(node.Item is { IsPage: true, IsFolder: false, HasNavigationBarPages: false });
        Assert.True(node.Children.IsEmpty);
    }

    [Fact]
    public void WhenTheOnlySidebarPageOfAFolderIsNotReadable_ThenTheFolderHasNoSidebarPages()
    {
        // Arrange
        var secret = CreatePage();
        var root = CreateFolder(new() { ["Docs"] = CreateFolder(new() { ["Secret.md"] = secret, ["TopBar.md"] = CreateTopBarPage() }) });
        var tree = BuildShared(root);
        _viewer.NotReadable.Add(secret);

        // Act
        var filtered = Filter(tree);

        // Assert
        Assert.True(Assert.Single(tree.Items).Item.HasNavigationBarPages);
        Assert.True(Assert.Single(filtered.Items).Item is { IsFolder: true, HasNavigationBarPages: false });
        Assert.Equal(["/Docs/TopBar.md"], filtered.AppBarItems.Select(item => item.Path));
    }

    [Fact]
    public void WhenFoldersAreNested_ThenOnlyThoseThatLeadToAReadablePageAreShown()
    {
        // Arrange
        var secret = CreatePage();
        var root = CreateFolder(new()
        {
            ["Hidden"] = CreateFolder(new() { ["Inner"] = CreateFolder(new() { ["Secret.md"] = secret }) }),
            ["Shown"] = CreateFolder(new()
            {
                ["Empty"] = CreateFolder(new() { ["Secret.md"] = secret }),
                ["Inner"] = CreateFolder(new() { ["Open.md"] = CreatePage() })
            })
        });
        _viewer.NotReadable.Add(secret);

        // Act
        var filtered = Filter(BuildShared(root));

        // Assert
        Assert.Equal(["/Shown", "  /Shown/Inner", "    /Shown/Inner/Open.md"], Describe(filtered.Items));
    }

    [Fact]
    public void WhenAReadablePageIsBelowAnUnreadableFolder_ThenItIsShownOnlyBelowItsReadableFolder()
    {
        // Arrange
        var page = CreatePage();
        var hidden = CreateFolder(new() { ["Page.md"] = page });
        var root = CreateFolder(new() { ["Open"] = CreateFolder(new() { ["Page.md"] = page }), ["Vault"] = hidden });
        var tree = BuildShared(root);
        _viewer.NotReadable.Add(hidden);

        // Act
        var filtered = Filter(tree);

        // Assert
        Assert.Equal(["/Open", "/Vault"], tree.Items.Select(node => node.Item.Path));
        var folder = Assert.Single(filtered.Items);
        Assert.Equal("/Open", folder.Item.Path);
        Assert.Same(page, Assert.Single(folder.Children).Item.Subject);
    }

    // A known limit: the link names the hidden folder, and it does not open for the viewer.
    [Fact]
    public void WhenAReadablePageIsHeldFirstByAnUnreadableFolder_ThenItKeepsItsPathThroughThatFolder()
    {
        // Arrange
        var page = CreatePage();
        var hidden = CreateFolder(new() { ["Page.md"] = page });
        var root = CreateFolder(new() { ["Vault"] = hidden, ["Open"] = CreateFolder(new() { ["Page.md"] = page }) });
        _viewer.NotReadable.Add(hidden);

        // Act
        var filtered = Filter(BuildShared(root));

        // Assert
        Assert.Equal(["/Open", "  /Vault/Page.md"], Describe(filtered.Items));
    }

    [Fact]
    public void WhenTheFirstOfTwoSubjectsWithTheSamePathIsNotReadable_ThenTheSecondIsNotShownEither()
    {
        // Arrange: a key of the inlined children equals the name of a property, so both pages have one path.
        var secret = CreatePage();
        var ambiguous = new NavigationTestAmbiguousFolder(_context) { Page = secret, Children = new() { ["Page"] = CreatePage() } };
        var root = CreateFolder(new() { ["Ambiguous"] = ambiguous, ["Page.md"] = CreatePage() });
        var tree = BuildShared(root);
        _viewer.NotReadable.Add(secret);

        // Act
        var filtered = Filter(tree);

        // Assert
        Assert.Same(secret, Assert.Single(GetNode(tree.Items, "/Ambiguous").Children).Item.Subject);
        Assert.Equal(["/Page.md"], Describe(filtered.Items));
    }

    [Fact]
    public void WhenAFolderLeadsToAReadablePageOnlyThroughAnUnreadableFolder_ThenItIsLeftOutRatherThanShownEmpty()
    {
        // Arrange
        var page = CreatePage();
        var hidden = CreateFolder(new() { ["Page.md"] = page });
        var root = CreateFolder(new() { ["Outer"] = CreateFolder(new() { ["Vault"] = hidden }), ["Page.md"] = page });
        _viewer.NotReadable.Add(hidden);

        // Act
        var filtered = Filter(BuildShared(root));

        // Assert
        Assert.Same(page, Assert.Single(filtered.Items).Item.Subject);
    }

    [Fact]
    public void WhenATopBarPageIsNotReadable_ThenTheTopBarDoesNotShowIt()
    {
        // Arrange
        var secret = CreateTopBarPage();
        var root = CreateFolder(new() { ["Alpha"] = CreateTopBarPage(), ["Beta"] = secret, ["Docs"] = CreateFolder(new() { ["Gamma"] = CreateTopBarPage() }) });
        var tree = BuildShared(root);
        _viewer.NotReadable.Add(secret);

        // Act
        var filtered = Filter(tree);

        // Assert
        Assert.Equal(["/Alpha", "/Beta", "/Docs/Gamma"], tree.AppBarItems.Select(item => item.Path));
        Assert.Equal(["/Alpha", "/Docs/Gamma"], filtered.AppBarItems.Select(item => item.Path));
    }

    [Fact]
    public void WhenATopBarPageHasOnlyUnreadablePagesBelow_ThenItsTopBarItemDoesNotTellOfThem()
    {
        // Arrange
        var secret = CreatePage();
        var page = new NavigationTestTopBarFolderPage(_context) { Children = new() { ["Secret.md"] = secret } };
        var root = CreateFolder(new() { ["Page"] = page });
        var tree = BuildShared(root);
        _viewer.NotReadable.Add(secret);

        // Act
        var filtered = Filter(tree);

        // Assert
        Assert.True(Assert.Single(tree.AppBarItems) is { IsFolder: true, HasNavigationBarPages: true });
        Assert.True(Assert.Single(filtered.AppBarItems) is { IsFolder: false, HasNavigationBarPages: false });
        Assert.Same(filtered, Filter(tree, filtered));
    }

    [Fact]
    public void WhenAReadableTopBarPageIsBelowAnUnreadableFolder_ThenTheTopBarStillShowsIt()
    {
        // Arrange
        var page = CreateTopBarPage();
        var hidden = CreateFolder(new() { ["Page"] = page });
        var root = CreateFolder(new() { ["Vault"] = hidden });
        _viewer.NotReadable.Add(hidden);

        // Act
        var filtered = Filter(BuildShared(root));

        // Assert
        Assert.Empty(filtered.Items);
        Assert.Same(page, Assert.Single(filtered.AppBarItems).Subject);
    }

    [Fact]
    public void WhenTheFirstPlaceOfATopBarPageIsNotReadable_ThenTheTopBarKeepsTheOrderOfTheSharedTree()
    {
        // Arrange
        var page = CreateTopBarPage();
        var hidden = CreateFolder(new() { ["Page"] = page });
        var root = CreateFolder(new()
        {
            ["A"] = hidden,
            ["B"] = CreateTopBarPage(),
            ["C"] = CreateFolder(new() { ["Page"] = page, ["Sidebar.md"] = CreatePage() })
        });
        _viewer.NotReadable.Add(hidden);

        // Act
        var filtered = Filter(BuildShared(root));

        // Assert: Home opens the first of these.
        Assert.Equal(["/A/Page", "/B"], filtered.AppBarItems.Select(item => item.Path));
        Assert.Equal(["/B", "/C", "  /A/Page", "  /C/Sidebar.md"], Describe(filtered.Items));
    }

    [Fact]
    public void WhenTheTitleAndIconOfAReadableSubjectAreNotReadable_ThenTheEntryStillShowsThem()
    {
        // Arrange
        var page = new NavigationTestNamedPage(_context) { Name = "Named" };
        var root = CreateFolder(new() { ["Page"] = page });
        foreach (var property in page.TryGetRegisteredSubject()!.Properties)
        {
            _viewer.CannotRead.Add(property);
        }

        // Act
        var filtered = Filter(BuildShared(root));

        // Assert
        Assert.Equal("Named", Assert.Single(filtered.Items).Item.Title);
    }

    [Fact]
    public void WhenAFolderInACycleIsReachedFirstThroughAnUnreadableFolder_ThenItsPagesShowBelowTheReadableOne()
    {
        // Arrange: the shared tree expands C below the vault, and shows it as a leaf below D.
        var c = CreateFolder(new());
        var d = CreateFolder(new());
        var vault = CreateFolder(new());
        var root = CreateFolder(new() { ["A"] = vault, ["D"] = d });
        d.Children = new() { ["C"] = c };
        c.Children = new() { ["D"] = d, ["Page.md"] = CreatePage() };
        vault.Children = new() { ["C"] = c };
        var tree = BuildShared(root);
        _viewer.NotReadable.Add(vault);

        // Act
        var filtered = Filter(tree);

        // Assert
        Assert.True(Assert.Single(GetNode(tree.Items, "/D").Children).Children.IsEmpty);
        Assert.Equal(["/D", "  /D/C", "    /D", "    /D/C/Page.md"], Describe(filtered.Items));
    }

    [Fact]
    public void WhenTheOnlyPageOfACycleIsNotReadable_ThenNoFolderOfTheCycleIsShown()
    {
        // Arrange
        var secret = CreatePage();
        var a = CreateFolder(new());
        var b = CreateFolder(new());
        var root = CreateFolder(new() { ["A"] = a, ["B"] = b, ["Page.md"] = CreatePage() });
        a.Children = new() { ["B"] = b, ["Secret.md"] = secret };
        b.Children = new() { ["A"] = a };
        _viewer.NotReadable.Add(secret);

        // Act
        var filtered = Filter(BuildShared(root));

        // Assert
        Assert.Equal(["/Page.md"], Describe(filtered.Items));
    }

    [Fact]
    public void WhenEverythingIsReadable_ThenTheSharedTreeItselfIsShown()
    {
        // Arrange
        var a = CreateFolder(new());
        var b = CreateFolder(new());
        var root = CreateFolder(new() { ["A"] = a, ["B"] = b, ["TopBar"] = CreateTopBarPage() });
        a.Children = new() { ["B"] = b, ["Page.md"] = CreatePage() };
        b.Children = new() { ["A"] = a };
        var tree = BuildShared(root);

        // Act
        var filtered = Filter(tree);

        // Assert
        Assert.Same(tree, filtered);
    }

    [Fact]
    public void WhenNothingIsReadable_ThenTheTreeIsEmpty()
    {
        // Arrange
        var root = CreateFolder(new() { ["Docs"] = CreateFolder(new() { ["Page.md"] = CreatePage() }), ["TopBar"] = CreateTopBarPage() });

        // Act
        var filtered = NavigationTreeFilter.Filter(BuildShared(root), FilteredNavigationTree.Empty, FixedPermissions.DenyAll, FailOnFailedCheck).Tree;

        // Assert
        Assert.Empty(filtered.Items);
        Assert.Empty(filtered.AppBarItems);
    }

    [Fact]
    public void WhenTheCheckOfASubjectThrows_ThenOnlyItIsLeftOut()
    {
        // Arrange
        var failing = CreatePage();
        var root = CreateFolder(new() { ["Failing.md"] = failing, ["Page.md"] = CreatePage() });
        var permissions = new Mock<IUserPermissions>();
        permissions
            .Setup(viewer => viewer.CanRead(It.IsAny<RegisteredSubject>()))
            .Returns((RegisteredSubject subject) => ReferenceEquals(subject.Subject, failing) ? throw new InvalidOperationException() : true);
        var failedChecks = new List<IInterceptorSubject>();

        // Act
        var filtered = NavigationTreeFilter.Filter(BuildShared(root), FilteredNavigationTree.Empty, permissions.Object, (subject, _) => failedChecks.Add(subject)).Tree;

        // Assert
        Assert.Equal(["/Page.md"], Describe(filtered.Items));
        Assert.Same(failing, Assert.Single(failedChecks));
    }

    [Fact]
    public void WhenNothingChanged_ThenFilteringAgainReturnsTheSameTree()
    {
        // Arrange
        var secret = CreatePage();
        var root = CreateFolder(new() { ["Docs"] = CreateFolder(new() { ["Open.md"] = CreatePage(), ["Secret.md"] = secret }) });
        var tree = BuildShared(root);
        _viewer.NotReadable.Add(secret);
        var first = Filter(tree);

        // Act
        var second = Filter(tree, first);

        // Assert
        Assert.NotSame(tree, first);
        Assert.Same(first, second);
    }

    [Fact]
    public void WhenTheSharedTreeAndTheAnswersAreTheSame_ThenEveryEntryIsAskedAboutAgainAndNothingIsBuilt()
    {
        // Arrange
        var secret = CreatePage();
        var failing = CreatePage();
        var root = CreateFolder(new() { ["Docs"] = CreateFolder(new() { ["Failing.md"] = failing, ["Open.md"] = CreatePage(), ["Secret.md"] = secret }) });
        var tree = BuildShared(root);
        var asked = new List<IInterceptorSubject>();
        var permissions = new Mock<IUserPermissions>();
        permissions
            .Setup(viewer => viewer.CanRead(It.IsAny<RegisteredSubject>()))
            .Returns((RegisteredSubject subject) =>
            {
                asked.Add(subject.Subject);
                return ReferenceEquals(subject.Subject, failing) ? throw new InvalidOperationException() : !ReferenceEquals(subject.Subject, secret);
            });
        var first = NavigationTreeFilter.Filter(tree, FilteredNavigationTree.Empty, permissions.Object, (_, _) => { });
        var askedFirst = asked.ToArray();
        asked.Clear();

        // Act
        var second = NavigationTreeFilter.Filter(tree, first, permissions.Object, (_, _) => { });

        // Assert
        Assert.Equal(5, askedFirst.Length);
        Assert.Equal(askedFirst, asked);
        Assert.Same(first, second);
        Assert.Equal(["/Docs", "  /Docs/Open.md"], Describe(second.Tree.Items));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenOneAnswerChangesForTheSameSharedTree_ThenTheTreeFollowsIt(bool isReadableAfterwards)
    {
        // Arrange
        var page = CreatePage();
        var tree = BuildShared(CreateFolder(new() { ["Open.md"] = CreatePage(), ["Page.md"] = page }));
        SetReadable(!isReadableAfterwards);
        var first = NavigationTreeFilter.Filter(tree, FilteredNavigationTree.Empty, _viewer, FailOnFailedCheck);

        // Act
        SetReadable(isReadableAfterwards);
        var second = NavigationTreeFilter.Filter(tree, first, _viewer, FailOnFailedCheck);
        var third = NavigationTreeFilter.Filter(tree, second, _viewer, FailOnFailedCheck);

        // Assert
        string[] all = ["/Open.md", "/Page.md"];
        string[] withoutPage = ["/Open.md"];
        Assert.Equal(isReadableAfterwards ? withoutPage : all, Describe(first.Tree.Items));
        Assert.Equal(isReadableAfterwards ? all : withoutPage, Describe(second.Tree.Items));
        Assert.Same(second, third);

        void SetReadable(bool isReadable)
        {
            if (isReadable)
            {
                _viewer.NotReadable.Remove(page);
            }
            else
            {
                _viewer.NotReadable.Add(page);
            }
        }
    }

    [Fact]
    public void WhenAnUnreadablePageIsRenamed_ThenTheViewerKeepsTheSameTree()
    {
        // Arrange
        var secret = new NavigationTestNamedPage(_context) { Name = "Before" };
        var root = CreateFolder(new() { ["Docs"] = CreateFolder(new() { ["Open.md"] = CreatePage(), ["Secret"] = secret }) });
        var before = BuildShared(root);
        _viewer.NotReadable.Add(secret);
        var first = Filter(before);
        secret.Name = "After";
        var after = BuildShared(root, before);

        // Act
        var second = Filter(after, first);

        // Assert
        Assert.NotSame(before.Items[0], after.Items[0]);
        Assert.Same(first, second);
    }

    [Fact]
    public void WhenOneFolderChanges_ThenTheNodesOfTheOthersKeepTheirInstance()
    {
        // Arrange: a hidden page in each folder, so that no node of a folder is one of the shared tree.
        var secret = CreatePage();
        var named = new NavigationTestNamedPage(_context) { Name = "Before" };
        var root = CreateFolder(new()
        {
            ["Changed"] = CreateFolder(new() { ["Named"] = named, ["Open.md"] = CreatePage(), ["Secret.md"] = secret }),
            ["Kept"] = CreateFolder(new() { ["Open.md"] = CreatePage(), ["Secret.md"] = secret })
        });
        var before = BuildShared(root);
        _viewer.NotReadable.Add(secret);
        var first = Filter(before);
        named.Name = "After";

        // Act
        var second = Filter(BuildShared(root, before), first);

        // Assert
        Assert.NotSame(GetNode(before.Items, "/Kept"), GetNode(first.Items, "/Kept"));
        Assert.Same(GetNode(first.Items, "/Kept"), GetNode(second.Items, "/Kept"));
        var changedBefore = GetNode(first.Items, "/Changed");
        var changedAfter = GetNode(second.Items, "/Changed");
        Assert.NotSame(changedBefore, changedAfter);
        Assert.Same(GetNode(changedBefore.Children, "/Changed/Open.md"), GetNode(changedAfter.Children, "/Changed/Open.md"));
        Assert.Equal("After", GetNode(changedAfter.Children, "/Changed/Named").Item.Title);
    }

    [Fact]
    public void WhenFoldersAreDeeplyNested_ThenFilteringDoesNotOverflowTheStack()
    {
        // Arrange
        const int depth = 5_000;
        var secret = CreatePage();
        var root = CreateFolder(new());
        var folder = root;
        for (var index = 0; index < depth; index++)
        {
            var next = CreateFolder(new());
            folder.Children = new() { ["F"] = next };
            folder = next;
        }

        folder.Children = new() { ["Page.md"] = CreatePage(), ["Secret.md"] = secret };
        _viewer.NotReadable.Add(secret);

        // The path resolver recurses once per ancestor, which overflows the default stack of Windows at this depth.
        NavigationTree? tree = null;
        RunWithStackSize(64 * 1024 * 1024, () => tree = BuildShared(root));

        // Act
        NavigationTree? filtered = null;
        RunWithStackSize(256 * 1024, () => filtered = Filter(tree!));

        // Assert
        var nodes = filtered!.Items;
        for (var index = 1; index < depth; index++)
        {
            nodes = Assert.Single(nodes).Children;
        }

        Assert.EndsWith("/Page.md", Assert.Single(Assert.Single(nodes).Children).Item.Path);
    }

    private static void RunWithStackSize(int maximumStackSize, Action action)
    {
        var thread = new Thread(() => action(), maximumStackSize);
        thread.Start();
        thread.Join();
    }
}
