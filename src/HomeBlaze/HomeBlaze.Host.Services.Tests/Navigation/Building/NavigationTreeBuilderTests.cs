using System.Collections.Immutable;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Components.Abstractions.Pages;
using HomeBlaze.Host.Services.Navigation;
using HomeBlaze.Host.Services.Navigation.Building;
using HomeBlaze.Host.Services.Tests.Navigation.Models;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Recorder;
using Xunit;

namespace HomeBlaze.Host.Services.Tests.Navigation.Building;

public class NavigationTreeBuilderTests
{
    private readonly IInterceptorSubjectContext _context;
    private readonly NavigationTestParent _root;
    private readonly SubjectComponentRegistry _componentRegistry;

    public NavigationTreeBuilderTests()
    {
        _context = InterceptorSubjectContext
            .Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithReadPropertyRecorder();

        _root = new NavigationTestParent(_context);

        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(NavigationTreeBuilderTests).Assembly);
        _componentRegistry = new SubjectComponentRegistry(typeProvider);
    }

    private NavigationTreeBuilder CreateBuilder(IInterceptorSubject root)
        => new(_componentRegistry, new SubjectPathResolver(_context, () => root), NullLogger.Instance);

    private NavigationTree Build(IInterceptorSubject root)
        => Build(CreateBuilder(root), root, NavigationTree.Empty);

    // With the graph's structure version, so that a later build keeps the structure while the graph's structure is unchanged.
    private NavigationTree Build(NavigationTreeBuilder builder, IInterceptorSubject root, NavigationTree previous)
        => builder.Build(root, previous, pathsVersion: 0, _context.GetService<ISubjectRegistry>().StructureVersion);

    private NavigationTestFolder CreateFolder(
        Dictionary<string, IInterceptorSubject> children, ImmutableArray<string> childOrder = default)
        => new(_context)
        {
            Children = children,
            ChildOrder = childOrder.IsDefault ? [] : childOrder
        };

    private NavigationTestTopBarPage CreateTopBarPage(AppBarAlignment alignment = AppBarAlignment.Left)
        => new(_context) { AppBarAlignment = alignment };

    private static ImmutableDictionary<string, JsonElement> ParseMetadata(string json)
        => JsonElement.Parse(json).EnumerateObject()
            .ToImmutableDictionary(property => property.Name, property => property.Value);

    private static NavigationNode GetNode(ImmutableArray<NavigationNode> nodes, string path)
        => nodes.Single(node => node.Item.Path == path);

    [Fact]
    public void WhenPagesAreReferencedFromTwoProperties_ThenTreeContainsBoth()
    {
        // Arrange
        _root.First = new NavigationTestPage(_context);
        _root.Second = new NavigationTestPage(_context);

        // Act
        var tree = Build(_root);

        // Assert
        Assert.Equal(["/First", "/Second"], tree.Items.Select(node => node.Item.Path).Order());
        Assert.All(tree.Items, node => Assert.True(node.Item.IsPage));
        Assert.All(tree.Items, node => Assert.True(node.Children.IsEmpty));
    }

    [Fact]
    public void WhenSamePageIsReferencedFromTwoProperties_ThenTreeContainsItOnce()
    {
        // Arrange
        var page = new NavigationTestPage(_context);
        _root.First = page;
        _root.Second = page;

        // Act
        var tree = Build(_root);

        // Assert
        var node = Assert.Single(tree.Items);
        Assert.Same(page, node.Item.Subject);
    }

    [Fact]
    public void WhenParentHasChildOrder_ThenItemsFollowIt()
    {
        // Arrange
        _root.Folder = CreateFolder(
            new()
            {
                ["a.md"] = new NavigationTestPage(_context),
                ["b.md"] = new NavigationTestPage(_context),
                ["c.md"] = new NavigationTestPage(_context)
            },
            ["c.md", "a.md"]);

        // Act
        var tree = Build(_root);

        // Assert
        var folder = Assert.Single(tree.Items);
        Assert.Equal("/Folder", folder.Item.Path);
        Assert.Equal(["/Folder/c.md", "/Folder/a.md", "/Folder/b.md"], folder.Children.Select(node => node.Item.Path));
    }

    [Fact]
    public void WhenTopBarPageIsInNestedFolder_ThenAppBarItemsContainIt()
    {
        // Arrange
        var claude = CreateTopBarPage();
        var root = CreateFolder(new()
        {
            ["Agents"] = CreateFolder(new() { ["Claude"] = claude }),
            ["Readme.md"] = new NavigationTestPage(_context)
        });

        // Act
        var tree = Build(root);

        // Assert
        var item = Assert.Single(tree.AppBarItems);
        Assert.Same(claude, item.Subject);
        Assert.Equal("/Agents/Claude", item.Path);
        Assert.Equal(["/Agents/Claude"], GetNode(tree.Items, "/Agents").Children.Select(node => node.Item.Path));
    }

    [Fact]
    public void WhenTopBarPagesAreOnSeveralLevels_ThenAppBarItemsFollowNavigationOrder()
    {
        // Arrange
        var root = CreateFolder(
            new()
            {
                ["Alpha"] = CreateTopBarPage(),
                ["Folder"] = CreateFolder(
                    new()
                    {
                        ["X"] = CreateTopBarPage(),
                        ["Y"] = CreateTopBarPage(),
                        ["Page.md"] = new NavigationTestPage(_context)
                    },
                    ["Y", "X"]),
                ["Zulu"] = CreateTopBarPage()
            },
            ["Zulu", "Folder"]);

        // Act
        var tree = Build(root);

        // Assert
        Assert.Equal(["/Zulu", "/Folder/Y", "/Folder/X", "/Alpha"], tree.AppBarItems.Select(item => item.Path));
        Assert.Equal(["/Zulu", "/Folder", "/Alpha"], tree.Items.Select(node => node.Item.Path));
        Assert.Equal(
            ["/Folder/Y", "/Folder/X", "/Folder/Page.md"],
            GetNode(tree.Items, "/Folder").Children.Select(node => node.Item.Path));
    }

    [Fact]
    public void WhenTopBarPagesAreAlignedLeftAndRight_ThenEachAlignmentKeepsNavigationOrder()
    {
        // Arrange
        var root = CreateFolder(
            new()
            {
                ["A"] = CreateTopBarPage(AppBarAlignment.Right),
                ["B"] = CreateTopBarPage(),
                ["Folder"] = CreateFolder(new()
                {
                    ["C"] = CreateTopBarPage(AppBarAlignment.Right),
                    ["D"] = CreateTopBarPage()
                }),
                ["E"] = CreateTopBarPage(AppBarAlignment.Right),
                ["F"] = CreateTopBarPage()
            },
            ["A", "B", "Folder", "E", "F"]);

        // Act
        var tree = Build(root);

        // Assert
        Assert.Equal(
            ["/B", "/Folder/D", "/F"],
            tree.AppBarItems.Where(item => item.Alignment == AppBarAlignment.Left).Select(item => item.Path));
        Assert.Equal(
            ["/A", "/Folder/C", "/E"],
            tree.AppBarItems.Where(item => item.Alignment == AppBarAlignment.Right).Select(item => item.Path));
    }

    [Fact]
    public void WhenFoldersReferenceEachOther_ThenAppBarItemsListEachPageOnce()
    {
        // Arrange
        var page = CreateTopBarPage();
        var first = CreateFolder(new() { ["Page"] = page });
        var root = CreateFolder(new() { ["First"] = first });
        var second = CreateFolder(new() { ["First"] = first });
        first.Children = new Dictionary<string, IInterceptorSubject>(first.Children) { ["Second"] = second };

        // Act
        var tree = Build(root);

        // Assert
        var item = Assert.Single(tree.AppBarItems);
        Assert.Same(page, item.Subject);
    }

    [Fact]
    public void WhenTopBarPageIsInTwoFolders_ThenAppBarItemsListItAtItsFirstPlace()
    {
        // Arrange
        var shared = CreateTopBarPage();
        var root = CreateFolder(
            new()
            {
                ["First"] = CreateFolder(new() { ["Shared"] = shared }),
                ["Own"] = CreateTopBarPage(),
                ["Second"] = CreateFolder(new() { ["Shared"] = shared })
            },
            ["First", "Own", "Second"]);

        // Act
        var tree = Build(root);

        // Assert
        Assert.Equal(2, tree.AppBarItems.Length);
        Assert.Same(shared, tree.AppBarItems[0].Subject);
        Assert.Equal("/Own", tree.AppBarItems[1].Path);
    }

    [Fact]
    public void WhenFolderHasOnlyTopBarPages_ThenItIsNoNavigationBarFolder()
    {
        // Arrange
        var root = CreateFolder(new()
        {
            ["Agents"] = CreateFolder(new() { ["Claude"] = CreateTopBarPage() }),
            ["Docs"] = CreateFolder(new() { ["Readme.md"] = new NavigationTestPage(_context) })
        });

        // Act
        var tree = Build(root);

        // Assert
        var agents = GetNode(tree.Items, "/Agents").Item;
        var docs = GetNode(tree.Items, "/Docs").Item;
        Assert.True(agents.IsFolder);
        Assert.False(agents.HasNavigationBarPages);
        Assert.True(docs.IsFolder);
        Assert.True(docs.HasNavigationBarPages);
    }

    [Fact]
    public void WhenFolderHasNavigationBarPageBelowTopBarPage_ThenItIsNavigationBarFolder()
    {
        // Arrange
        var root = CreateFolder(new()
        {
            ["Agents"] = CreateFolder(new()
            {
                ["Claude"] = CreateTopBarPage(),
                ["Notes"] = CreateFolder(new() { ["Readme.md"] = new NavigationTestPage(_context) })
            })
        });

        // Act
        var tree = Build(root);

        // Assert
        var node = Assert.Single(tree.Items);
        Assert.True(node.Item.HasNavigationBarPages);
    }

    [Fact]
    public void WhenSidebarFolderIsAlsoBelowTopBarFolder_ThenItsSidebarPageCounts()
    {
        // Arrange
        var shared = CreateFolder(new() { ["Readme.md"] = new NavigationTestPage(_context) });
        var topBarFolder = CreateFolder(new() { ["Shared"] = shared });
        var metadata = ParseMetadata("""{ "location": "AppBar" }""");
        topBarFolder.TryGetRegisteredSubject()!.AddProperty(KnownAttributes.Metadata, metadata.GetType(), _ => metadata, null);

        var root = CreateFolder(new()
        {
            ["Agents"] = CreateFolder(new()
            {
                ["Hidden"] = topBarFolder,
                ["Shared"] = shared
            })
        });

        // Act
        var tree = Build(root);

        // Assert
        var node = Assert.Single(tree.Items);
        Assert.True(node.Item.HasNavigationBarPages);
    }

    [Fact]
    public void WhenSidebarPageIsOnlyBelowTopBarPage_ThenFolderIsNoNavigationBarFolder()
    {
        // Arrange
        var topBarPageWithChildren = new NavigationTestTopBarFolderPage(_context)
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Readme.md"] = new NavigationTestPage(_context) }
        };
        var root = CreateFolder(new()
        {
            ["Agents"] = CreateFolder(new() { ["Claude"] = topBarPageWithChildren })
        });

        // Act
        var tree = Build(root);

        // Assert
        var node = Assert.Single(tree.Items);
        Assert.True(node.Item.IsFolder);
        Assert.False(node.Item.HasNavigationBarPages);
    }

    [Fact]
    public void WhenAChildIsNotBrowsable_ThenNavigationLeavesItOutWithWhatItHolds()
    {
        // Arrange
        var root = CreateFolder(new()
        {
            ["Hidden"] = new NavigationTestHiddenPage(_context),
            ["Folder"] = CreateFolder(new() { ["Hidden"] = new NavigationTestHiddenPage(_context) }),
            ["Shown"] = new NavigationTestPage(_context)
        });

        // Act
        var tree = Build(root);

        // Assert
        Assert.Equal(["Shown"], tree.Items.Select(node => node.Item.Title));
    }

    [Fact]
    public void WhenPagesAreInTheAppBarMenu_ThenTheirItemsHaveTheMenuAlignmentAndFollowNavigationOrder()
    {
        // Arrange
        var root = CreateFolder(
            new()
            {
                ["a.md"] = new NavigationTestMenuPage(_context) { NavigationTitle = "Alpha" },
                ["b.md"] = new NavigationTestMenuPage(_context) { NavigationTitle = "Bravo" },
                ["c.md"] = new NavigationTestMenuPage(_context) { NavigationTitle = "Charlie" },
                ["r.md"] = new NavigationTestMenuPage(_context) { NavigationTitle = "Right", AppBarAlignment = AppBarAlignment.Right }
            },
            ["r.md", "c.md"]);

        // Act
        var tree = Build(root);

        // Assert
        var items = tree.AppBarItems.Where(item => item.Alignment == AppBarAlignment.Menu).ToList();
        Assert.Equal(["Charlie", "Alpha", "Bravo"], items.Select(item => item.Title));
        Assert.All(items, item => Assert.Equal("Lightbulb", item.Icon));
    }

    [Fact]
    public void WhenNothingChanged_ThenBuildReturnsThePreviousTree()
    {
        // Arrange
        var root = CreateFolder(new()
        {
            ["Agents"] = CreateFolder(new() { ["Claude"] = CreateTopBarPage() }),
            ["Docs"] = CreateFolder(new() { ["Readme.md"] = new NavigationTestPage(_context) }),
            ["Index.md"] = new NavigationTestPage(_context)
        });
        var builder = CreateBuilder(root);
        var first = Build(builder, root, NavigationTree.Empty);

        // Act
        var second = Build(builder, root, first);

        // Assert
        Assert.Same(first, second);
    }

    [Fact]
    public void WhenNothingChangedAndAPageIsInTwoFolders_ThenBuildReturnsThePreviousTree()
    {
        // Arrange
        var shared = CreateTopBarPage();
        var root = CreateFolder(
            new()
            {
                ["First"] = CreateFolder(new() { ["Shared"] = shared }),
                ["Own"] = CreateTopBarPage(),
                ["Second"] = CreateFolder(new() { ["Shared"] = shared })
            },
            ["First", "Own", "Second"]);
        var builder = CreateBuilder(root);
        var first = Build(builder, root, NavigationTree.Empty);

        // Act
        var second = Build(builder, root, first);

        // Assert
        Assert.Same(first, second);
    }

    [Fact]
    public void WhenOnePageTitleChanged_ThenUnchangedSiblingNodesKeepTheirInstance()
    {
        // Arrange
        var pageA = new NavigationTestPage(_context);
        var metadata = ParseMetadata("""{ "navTitle": "Alpha" }""");
        pageA.TryGetRegisteredSubject()!.AddProperty(KnownAttributes.Metadata, metadata.GetType(), _ => metadata, null);
        var root = CreateFolder(new()
        {
            ["Docs"] = CreateFolder(new()
            {
                ["a.md"] = pageA,
                ["b.md"] = new NavigationTestPage(_context)
            }),
            ["Other"] = CreateFolder(new() { ["c.md"] = new NavigationTestPage(_context) })
        });
        var builder = CreateBuilder(root);
        var first = Build(builder, root, NavigationTree.Empty);

        // Act
        metadata = ParseMetadata("""{ "navTitle": "Bravo" }""");
        var second = Build(builder, root, first);

        // Assert
        Assert.NotSame(first, second);
        var firstDocs = GetNode(first.Items, "/Docs");
        var secondDocs = GetNode(second.Items, "/Docs");
        Assert.Equal("Alpha", GetNode(firstDocs.Children, "/Docs/a.md").Item.Title);
        Assert.Equal("Bravo", GetNode(secondDocs.Children, "/Docs/a.md").Item.Title);
        Assert.NotSame(GetNode(firstDocs.Children, "/Docs/a.md"), GetNode(secondDocs.Children, "/Docs/a.md"));
        Assert.Same(GetNode(firstDocs.Children, "/Docs/b.md"), GetNode(secondDocs.Children, "/Docs/b.md"));
        Assert.Same(GetNode(first.Items, "/Other"), GetNode(second.Items, "/Other"));
    }

    [Fact]
    public void WhenFoldersReferenceEachOther_ThenTreeIsFinite()
    {
        // Arrange
        var first = CreateFolder(new());
        var root = CreateFolder(new() { ["First"] = first });
        var second = CreateFolder(new() { ["First"] = first });

        // The folder below its own folder comes first, so that the walk reaches it before the page.
        first.Children = new() { ["Second"] = second, ["Readme.md"] = new NavigationTestPage(_context) };

        // Act
        var tree = Build(root);

        // Assert
        var firstNode = Assert.Single(tree.Items);
        Assert.Equal(["/First/Readme.md", "/First/Second"], firstNode.Children.Select(node => node.Item.Path));
        var secondNode = GetNode(firstNode.Children, "/First/Second");
        Assert.True(secondNode.Item.IsFolder);
        Assert.True(secondNode.Item.HasNavigationBarPages);

        var firstAgain = Assert.Single(secondNode.Children);
        Assert.Same(first, firstAgain.Item.Subject);
        Assert.True(firstAgain.Children.IsEmpty);
        Assert.True(firstAgain.Item.IsFolder);
        Assert.True(firstAgain.Item.HasNavigationBarPages);
    }

    [Fact]
    public void WhenFoldersReferenceEachOtherFromTwoEntries_ThenTheFolderEnteredSecondShowsTheCycleAsALeaf()
    {
        // Arrange
        var a = CreateFolder(new());
        var b = CreateFolder(new());
        var root = CreateFolder(new() { ["A"] = a, ["B"] = b });

        // Connected after the root holds both, so that the root is the first parent of each and every path starts there.
        a.Children = new() { ["B"] = b, ["P.md"] = new NavigationTestPage(_context) };
        b.Children = new() { ["A"] = a };

        // Act
        var tree = Build(root);

        // Assert
        var nodeA = GetNode(tree.Items, "/A");
        Assert.Equal(["/B", "/A/P.md"], nodeA.Children.Select(node => node.Item.Path));
        Assert.Single(GetNode(nodeA.Children, "/B").Children);

        var cut = Assert.Single(GetNode(tree.Items, "/B").Children);
        Assert.Equal("/A", cut.Item.Path);
        Assert.True(cut.Children.IsEmpty);
    }

    [Fact]
    public void WhenTheFirstParentOfAFolderLeadsIntoACycle_ThenItsChildIsListedThroughTheNextParent()
    {
        // Arrange
        var start = CreateFolder(new());
        var end = CreateFolder(new());
        var page = new NavigationTestPage(_context);

        // Connected before the root holds them, so that each is the first parent of the other. Start gains a path
        // through the root later, its next parent, which the paths of End and its page follow.
        start.Children = new() { ["End"] = end };
        end.Children = new() { ["Start"] = start, ["P.md"] = page };
        var root = CreateFolder(new() { ["Start"] = start });

        // Act
        var tree = Build(root);

        // Assert
        var startNode = Assert.Single(tree.Items);
        Assert.Equal("/Start", startNode.Item.Path);
        Assert.True(startNode.Item.HasNavigationBarPages);

        var endNode = Assert.Single(startNode.Children);
        Assert.Same(end, endNode.Item.Subject);
        Assert.Equal("/Start/End", endNode.Item.Path);
        Assert.True(endNode.Item.HasNavigationBarPages);
        Assert.Equal(["/Start/End/P.md", "/Start"], endNode.Children.Select(node => node.Item.Path));
        Assert.True(GetNode(endNode.Children, "/Start").Children.IsEmpty);
        Assert.Same(page, GetNode(endNode.Children, "/Start/End/P.md").Item.Subject);
    }

    [Fact]
    public void WhenADeviceSubtreeIsDeep_ThenBuildDoesNotOverflowTheStack()
    {
        // Arrange
        var device = new NavigationTestDevice(_context);
        var root = CreateFolder(new() { ["Device"] = device });
        for (var depth = 0; depth < 100_000; depth++)
        {
            var child = new NavigationTestDevice(_context);
            device.Child = child;
            device = child;
        }

        // Act
        var tree = Build(root);

        // Assert
        Assert.True(tree.Items.IsEmpty);
        Assert.True(tree.AppBarItems.IsEmpty);
    }

    [Fact]
    public void WhenALocationIsReadDuringBuild_ThenOnlySubjectsWithPagesBelowAreRead()
    {
        // Arrange
        var sensor = new NavigationTestDevice(_context) { Title = "Sensor" };
        var device = new NavigationTestDevice(_context) { Title = "Device", Child = sensor };
        var metadata = ParseMetadata("""{ "location": "AppBar" }""");
        device.TryGetRegisteredSubject()!.AddProperty(KnownAttributes.Metadata, metadata.GetType(), _ => metadata, null);
        var docs = CreateFolder(new() { ["Readme.md"] = new NavigationTestPage(_context) });
        var root = CreateFolder(new()
        {
            ["Device"] = device,
            ["Docs"] = docs
        });
        var builder = CreateBuilder(root);
        var target = new RecordingTarget();

        // Act
        NavigationTree tree;
        using (ReadPropertyRecorder.RecordOnCurrentThread(target))
        {
            tree = Build(builder, root, NavigationTree.Empty);
        }

        // Assert
        Assert.Equal(["/Docs"], tree.Items.Select(node => node.Item.Path));
        Assert.Contains(target.Reads, property => ReferenceEquals(property.Subject, docs));
        Assert.DoesNotContain(target.Reads, property => ReferenceEquals(property.Subject, device));
        Assert.DoesNotContain(target.Reads, property => ReferenceEquals(property.Subject, sensor));
    }

    [Fact]
    public void WhenTheVersionsAreUnchanged_ThenTheGraphIsWalkedOnce()
    {
        // Arrange
        var root = CreateFolder(new() { ["Docs"] = CreateFolder(new() { ["Readme.md"] = new NavigationTestPage(_context) }) });
        var builder = CreateBuilder(root);
        var first = builder.Build(root, NavigationTree.Empty, pathsVersion: 4, structureVersion: 6);

        // Act
        var second = builder.Build(root, first, pathsVersion: 4, structureVersion: 6);

        // Assert
        Assert.Same(first, second);
        Assert.Equal(1, builder.StructureBuildCount);
    }

    [Theory]
    [InlineData(5, 6)]
    [InlineData(4, 8)]
    public void WhenAVersionChanges_ThenTheGraphIsWalkedAgain(long pathsVersion, long structureVersion)
    {
        // Arrange
        var root = CreateFolder(new() { ["Readme.md"] = new NavigationTestPage(_context) });
        var builder = CreateBuilder(root);
        var first = builder.Build(root, NavigationTree.Empty, pathsVersion: 4, structureVersion: 6);
        root.Children = new(root.Children) { ["Added.md"] = new NavigationTestPage(_context) };

        // Act
        var second = builder.Build(root, first, pathsVersion, structureVersion);

        // Assert
        Assert.Equal(2, builder.StructureBuildCount);
        Assert.Equal(["/Added.md", "/Readme.md"], second.Items.Select(node => node.Item.Path).Order());
    }

    [Fact]
    public void WhenTheStructureVersionIsOdd_ThenTheStructureIsNotKept()
    {
        // Arrange
        var root = CreateFolder(new() { ["Readme.md"] = new NavigationTestPage(_context) });
        var builder = CreateBuilder(root);
        var first = builder.Build(root, NavigationTree.Empty, pathsVersion: 4, structureVersion: 7);

        // Act
        builder.Build(root, first, pathsVersion: 4, structureVersion: 7);

        // Assert
        Assert.Equal(2, builder.StructureBuildCount);
    }

    [Fact]
    public void WhenAWalkThrowsAtTheSameVersions_ThenTheNextBuildWalksAgain()
    {
        // Arrange
        var root = CreateFolder(new() { ["Docs"] = CreateFolder(new() { ["Readme.md"] = new NavigationTestPage(_context) }) });
        var otherRoot = CreateFolder(new() { ["Other.md"] = new NavigationTestPage(_context) });
        var isPathResolutionBroken = false;
        var pathResolver = new SubjectPathResolver(
            _context, () => isPathResolutionBroken ? throw new InvalidOperationException("Broken.") : root);
        var builder = new NavigationTreeBuilder(_componentRegistry, pathResolver, NullLogger.Instance);
        builder.Build(root, NavigationTree.Empty, pathsVersion: 4, structureVersion: 6);

        // The walk of another root at the same versions throws after it overwrote the root's node.
        isPathResolutionBroken = true;
        Assert.Throws<InvalidOperationException>(
            () => builder.Build(otherRoot, NavigationTree.Empty, pathsVersion: 4, structureVersion: 6));
        isPathResolutionBroken = false;

        // Act
        var tree = builder.Build(root, NavigationTree.Empty, pathsVersion: 4, structureVersion: 6);

        // Assert
        Assert.Equal(3, builder.StructureBuildCount);
        Assert.Same(root, tree.Root);
        var docs = Assert.Single(tree.Items);
        Assert.Equal("/Docs", docs.Item.Path);
        Assert.Equal(["/Docs/Readme.md"], docs.Children.Select(node => node.Item.Path));
    }

    [Fact]
    public void WhenTheIconLocationAndAlignmentOfAPageThrow_ThenItShowsTheirDefaultsUntilTheyCanBeRead()
    {
        // Arrange
        var page = new NavigationTestFailingPage(_context) { IsFailing = true };
        var root = CreateFolder(new() { ["Docs"] = CreateFolder(new() { ["Page"] = page }) });
        var builder = CreateBuilder(root);

        // Act
        var failing = builder.Build(root, NavigationTree.Empty, pathsVersion: 4, structureVersion: 6);
        page.IsFailing = false;
        var healed = builder.Build(root, failing, pathsVersion: 4, structureVersion: 6);

        // Assert
        var failingDocs = Assert.Single(failing.Items);
        var failingPage = Assert.Single(failingDocs.Children).Item;
        Assert.Equal(NavigationLocation.NavBar, failingPage.Location);
        Assert.Equal(AppBarAlignment.Left, failingPage.Alignment);
        Assert.Equal(SubjectNavigationExtensions.DefaultNavigationIconName, failingPage.Icon);
        Assert.True(failingDocs.Item.HasNavigationBarPages);
        Assert.Empty(failing.AppBarItems);

        var healedDocs = Assert.Single(healed.Items);
        var healedPage = Assert.Single(healedDocs.Children).Item;
        Assert.Equal(NavigationLocation.AppBar, healedPage.Location);
        Assert.Equal(AppBarAlignment.Right, healedPage.Alignment);
        Assert.Equal("Star", healedPage.Icon);
        Assert.False(healedDocs.Item.HasNavigationBarPages);
        Assert.Same(page, Assert.Single(healed.AppBarItems).Subject);
        Assert.Equal(1, builder.StructureBuildCount);
    }

    [Fact]
    public void WhenTheRootChanges_ThenTheGraphOfTheNewRootIsWalked()
    {
        // Arrange
        IInterceptorSubject root = CreateFolder(new() { ["Old.md"] = new NavigationTestPage(_context) });
        var builder = new NavigationTreeBuilder(
            _componentRegistry, new SubjectPathResolver(_context, () => root), NullLogger.Instance);
        var first = builder.Build(root, NavigationTree.Empty, pathsVersion: 4, structureVersion: 6);
        root = CreateFolder(new() { ["New.md"] = new NavigationTestPage(_context) });

        // Act
        var second = builder.Build(root, first, pathsVersion: 4, structureVersion: 6);

        // Assert
        Assert.Equal(2, builder.StructureBuildCount);
        Assert.Same(root, second.Root);
        Assert.Equal(["/New.md"], second.Items.Select(node => node.Item.Path));
    }
}
