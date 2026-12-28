using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Pages;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking.Recorder;

namespace HomeBlaze.Storage.Tests.Pages;

public class MarkdownPageScopeTests
{
    private const string Namespace = "HomeBlaze.Storage.Tests.Pages";

    private static RenderExpression FindExpression(IEnumerable<IInterceptorSubject> subjects, string path) =>
        Flatten(subjects).OfType<RenderExpression>().Single(expression => expression.Text == path);

    private static IEnumerable<IInterceptorSubject> Flatten(IEnumerable<IInterceptorSubject> subjects)
    {
        foreach (var subject in subjects)
        {
            yield return subject;

            IInterceptorSubject?[] nested = subject switch
            {
                MarkdownFragment fragment => [.. fragment.Children.Values],
                TestPanel panel => [panel.Content, panel.Footer, .. panel.Rows, .. panel.Items],
                TestRow row => [row.Content],
                _ => []
            };

            foreach (var child in Flatten(nested.OfType<IInterceptorSubject>()))
            {
                yield return child;
            }
        }
    }

    private static TestReference FindReference(IPathScope page, string name) =>
        Assert.IsType<TestReference>(page.TryGetNamedSubject(name));

    private static List<string> RecordChangedProperties(IInterceptorSubject subject)
    {
        var propertyNames = new List<string>();
        ((INotifyPropertyChanged)subject).PropertyChanged += (_, arguments) => propertyNames.Add(arguments.PropertyName!);
        return propertyNames;
    }

    // What a render of the expression reads, with the values. The render runs again when one of them changes.
    private static Dictionary<PropertyReference, object?> GetReads(RenderExpression expression)
    {
        var scope = ReadPropertyRecorder.Start();
        expression.GetText(timeZone: null, FixedPermissions.Unrestricted);
        return scope.GetPropertiesAndDispose().ToDictionary(property => property, property => property.Metadata.GetValue!(property.Subject));
    }

    private static Task<MarkdownFile> AddPageAsync(MarkdownPageFixture fixture, string content, bool parseBeforeAttach) =>
        parseBeforeAttach
            ? fixture.AddPageParsedBeforeAttachAsync("page.md", content)
            : fixture.AddPageAsync("page.md", content);

    // One reference directly on the page, one in an open slot, and one in the content of a typed value of a list slot.
    private static string ReferencesAtEveryDepth(string path) => $$"""
        :: {{Namespace}}.TestReference#direct Path={{path}}
        ::

        :: {{Namespace}}.TestPanel#panel
        ::: {{Namespace}}.TestReference#inFragment Path={{path}}
        :::

        ::: Row Label=a
        :::: {{Namespace}}.TestReference#inRow Path={{path}}
        ::::
        :::

        ::: Footer
        :::: {{Namespace}}.TestLeaf#leaf Count=1
        ::::
        :::
        ::
        """;

    [Fact]
    public async Task WhenNamedSubjectIsNestedInASlot_ThenExpressionOnThePageResolvesItByName()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();

        // Act
        var page = await fixture.AddPageAsync("page.md", $$$"""
            :: {{{Namespace}}}.TestPanel#panel
            ::: {{{Namespace}}}.TestLeaf#leaf Count=42
            :::
            ::

            Count: {{ leaf/Count }}
            """);

        // Assert
        Assert.Equal("42", FindExpression(page.Children.Values, "leaf/Count").GetText(timeZone: null, FixedPermissions.Unrestricted));
    }

    [Fact]
    public async Task WhenExpressionIsNestedInASlot_ThenItResolvesNamesAndPagePropertiesFromThePage()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();

        // Act
        var page = await fixture.AddPageAsync("page.md", $$$"""
            :: {{{Namespace}}}.TestLeaf#leaf Name=Top
            ::

            :: {{{Namespace}}}.TestPanel#panel
            Nested {{ leaf/Name }} and {{ Title }}
            ::
            """);

        // Assert
        Assert.Equal("Top", FindExpression(page.Children.Values, "leaf/Name").GetText(timeZone: null, FixedPermissions.Unrestricted));
        Assert.Equal("Page", FindExpression(page.Children.Values, "Title").GetText(timeZone: null, FixedPermissions.Unrestricted));
    }

    [Fact]
    public async Task WhenSubjectIsNestedInASlot_ThenRelativePathResolvesFromThePage()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var other = await fixture.AddPageAsync("other.md", "other");
        var page = await fixture.AddPageAsync("page.md", $$"""
            :: {{Namespace}}.TestPanel#panel
            ::: {{Namespace}}.TestLeaf#leaf
            :::
            ::
            """);
        var leaf = Flatten(page.Children.Values).OfType<TestLeaf>().Single();
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var sibling = resolver.ResolveScopedSubject("../other.md", PathStyle.Canonical, leaf, FixedPermissions.Unrestricted);
        var named = resolver.ResolveScopedSubject("panel", PathStyle.Canonical, leaf, FixedPermissions.Unrestricted);
        var absolute = resolver.ResolveScopedSubject("/other.md", PathStyle.Canonical, leaf, FixedPermissions.Unrestricted);

        // Assert
        Assert.Same(other, sibling);
        Assert.Same(page.Children["panel"], named);
        Assert.Same(other, absolute);
    }

    [Fact]
    public async Task WhenSubjectHasNoScope_ThenScopedResolutionBehavesLikeTheUnscopedOne()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", "text");
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var scoped = resolver.ResolveScopedSubject("page.md", PathStyle.Canonical, fixture.Storage, FixedPermissions.Unrestricted);
        var unscoped = resolver.ResolveSubject("page.md", PathStyle.Canonical, fixture.Storage, FixedPermissions.Unrestricted);

        // Assert
        Assert.Same(page, unscoped);
        Assert.Same(unscoped, scoped);
    }

    [Fact]
    public async Task WhenEvaluatedContentIsRead_ThenNamesInsideBlocksAreResolved()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", $$$"""
            :: {{{Namespace}}}.TestPanel#panel
            ::: {{{Namespace}}}.TestLeaf#leaf Count=7
            :::
            ::

            Count: {{ leaf/Count }}
            """);

        // Act
        var evaluated = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Contains("Count: 7", evaluated);
    }

    [Fact]
    public async Task WhenEvaluatedContentIsRead_ThenExpressionInsideCodeStaysAsWritten()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", $$$"""
            :: {{{Namespace}}}.TestLeaf#leaf Count=7
            ::

            Count: {{ leaf/Count }}

            ~~~~markdown
            Example: {{ leaf/Count }}
            ~~~~
            """);

        // Act
        var evaluated = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Contains("Count: 7\n", evaluated);
        Assert.Contains("~~~~markdown\nExample: {{ leaf/Count }}\n~~~~", evaluated);
    }

    [Fact]
    public async Task WhenEvaluatedContentIsRead_ThenBracesInInlineCodeDoNotHideTheExpressionAfterThem()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", $$$"""
            :: {{{Namespace}}}.TestLeaf#leaf Count=7
            ::

            Write `{{ leaf/Count }}` or only `{{` to show {{ leaf/Count }} here.
            """);

        // Act
        var evaluated = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Contains("Write `{{ leaf/Count }}` or only `{{` to show 7 here.", evaluated);
    }

    [Theory]
    [InlineData("../other.md", false)]
    [InlineData("../other.md", true)]
    [InlineData("/other.md", false)]
    [InlineData("/other.md", true)]
    public async Task WhenPathIsUsedAtAnyDepth_ThenItResolvesFromThePage(string path, bool parseBeforeAttach)
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var other = await fixture.AddPageAsync("other.md", "other");

        // Act
        var page = await AddPageAsync(fixture, ReferencesAtEveryDepth(path), parseBeforeAttach);

        // Assert
        Assert.Same(other, FindReference(page, "direct").Resolved);
        Assert.Same(other, FindReference(page, "inFragment").Resolved);
        Assert.Same(other, FindReference(page, "inRow").Resolved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenNameIsUsedAtAnyDepth_ThenItResolvesTheNamedSubject(bool parseBeforeAttach)
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();

        // Act
        var page = await AddPageAsync(fixture, ReferencesAtEveryDepth("leaf"), parseBeforeAttach);

        // Assert
        var leaf = Flatten(page.Children.Values).OfType<TestLeaf>().Single();
        Assert.Same(leaf, FindReference(page, "direct").Resolved);
        Assert.Same(leaf, FindReference(page, "inFragment").Resolved);
        Assert.Same(leaf, FindReference(page, "inRow").Resolved);
    }

    [Theory]
    [InlineData("leaf/Count", 1)]
    [InlineData("Title", "Page")]
    [InlineData("../other.md/Title", "Other")]
    [InlineData("/other.md/Title", "Other")]
    public async Task WhenValueIsResolvedFromANestedSubject_ThenItsPathIsInPageScope(string path, object expected)
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        await fixture.AddPageAsync("other.md", "other");
        var page = await fixture.AddPageAsync("page.md", ReferencesAtEveryDepth("leaf"));
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var value = resolver.ResolveScopedValue(path, FindReference(page, "inRow"), FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("leaf")]
    [InlineData("leaf/")]
    [InlineData("")]
    public async Task WhenValuePathNamesNoProperty_ThenTheValueIsNull(string path)
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", ReferencesAtEveryDepth("leaf"));
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var value = resolver.ResolveScopedValue(path, FindReference(page, "inRow"), FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(value);
    }

    [Fact]
    public async Task WhenPathStartsWithBlockName_ThenScopedPropertyIsThePropertyOfThatBlock()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", $$$"""
            :: {{{Namespace}}}.TestLeaf#leaf Count=7
            ::
            """);
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var property = resolver.ResolveScopedProperty("leaf/Count", PathStyle.Canonical, page, FixedPermissions.Unrestricted);

        // Assert
        Assert.NotNull(property);
        Assert.Equal("Count", property.Name);
        Assert.Equal(7, property.GetValue());
    }

    [Theory]
    [InlineData("")]
    [InlineData("leaf/")]
    [InlineData("leaf/Missing")]
    [InlineData("nothing/Count")]
    public async Task WhenPathLeadsToNoProperty_ThenScopedPropertyIsNull(string path)
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", $$$"""
            :: {{{Namespace}}}.TestLeaf#leaf Count=7
            ::
            """);
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var property = resolver.ResolveScopedProperty(path, PathStyle.Canonical, page, FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(property);
    }

    [Fact]
    public async Task WhenSubjectIsNotOnAPage_ThenItsScopedPathResolvesFromTheSubjectItself()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", "text");
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();
        var reference = new TestReference(resolver) { Path = "../page.md" };

        // Act
        fixture.Storage.Children = new Dictionary<string, IInterceptorSubject>(fixture.Storage.Children) { ["reference"] = reference };

        // Assert
        Assert.Same(page, reference.Resolved);
        Assert.Equal("Page", resolver.ResolveScopedValue("../page.md/Title", reference, FixedPermissions.Unrestricted));
        Assert.Equal("Page", resolver.ResolveSubject("../page.md", PathStyle.Canonical, reference, FixedPermissions.Unrestricted)?.TryGetRegisteredProperty("Title")?.GetValue());
    }

    [Fact]
    public async Task WhenSubjectIsNotAttached_ThenItsScopedPathResolvesWithoutAScope()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var other = await fixture.AddPageAsync("other.md", "other");
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var relative = new TestReference(resolver) { Path = "../other.md" };
        var absolute = new TestReference(resolver) { Path = "/other.md" };

        // Assert
        Assert.Null(relative.Resolved);
        Assert.Same(other, absolute.Resolved);
    }

    [Fact]
    public async Task WhenSubjectHasSeveralParents_ThenItsScopeIsStillFound()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var other = await fixture.AddPageAsync("other.md", "other");
        var page = await fixture.AddPageAsync("page.md", $$"""
            :: {{Namespace}}.TestPanel#panel
            ::
            """);
        var panel = (TestPanel)page.Children["panel"];
        var leaf = new TestLeaf();
        panel.Content = leaf;
        panel.Footer = leaf;
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var sibling = resolver.ResolveScopedSubject("../other.md", PathStyle.Canonical, leaf, FixedPermissions.Unrestricted);
        var named = resolver.ResolveScopedSubject("panel", PathStyle.Canonical, leaf, FixedPermissions.Unrestricted);

        // Assert
        Assert.Same(other, sibling);
        Assert.Same(panel, named);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenNamedSubjectIsReplacedOnReload_ThenValuesOnThePageThatResolvedItsNameFollowTheNewSubject(bool parseBeforeAttach)
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var content = $$$"""
            :: {{{Namespace}}}.TestReference#reference Path=leaf
            ::

            :: {{{Namespace}}}.TestPanel#panel
            ::: {{{Namespace}}}.TestLeaf#leaf Count=1
            :::
            ::

            Top {{ leaf/Count }}
            """;
        var page = await AddPageAsync(fixture, content, parseBeforeAttach);
        var reference = FindReference(page, "reference");
        var expression = FindExpression(page.Children.Values, "leaf/Count");
        var firstLeaf = Flatten(page.Children.Values).OfType<TestLeaf>().Single();
        var referenceChanges = RecordChangedProperties(reference);
        var readsBefore = GetReads(expression);

        // Act
        // Removing an argument makes the reload create the subject again.
        await fixture.UpdatePageAsync(page, content.Replace("Count=1", "Name=New"));
        var secondLeaf = Flatten(page.Children.Values).OfType<TestLeaf>().Single();
        var readsAfter = GetReads(expression);
        secondLeaf.Count = 99;

        // Assert
        Assert.NotSame(firstLeaf, secondLeaf);
        Assert.Same(expression, FindExpression(page.Children.Values, "leaf/Count"));
        Assert.Same(secondLeaf, reference.Resolved);
        Assert.Contains(nameof(TestReference.Resolved), referenceChanges);
        Assert.Equal("99", expression.GetText(timeZone: null, FixedPermissions.Unrestricted));
        Assert.Contains(readsBefore, read => !Equals(read.Value, read.Key.Metadata.GetValue!(read.Key.Subject)));
        Assert.Contains(new PropertyReference(secondLeaf, nameof(TestLeaf.Count)), readsAfter);
    }

    [Fact]
    public async Task WhenNamedSubjectIsReplacedOnReload_ThenExpressionInASlotThatResolvedItsNameFollowsTheNewSubject()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var content = $$$"""
            :: {{{Namespace}}}.TestPanel#panel
            ::: {{{Namespace}}}.TestLeaf#leaf Count=1
            :::

            Nested {{ leaf/Count }}
            ::
            """;

        var page = await fixture.AddPageAsync("page.md", content);
        var expression = FindExpression(page.Children.Values, "leaf/Count");
        var readsBefore = GetReads(expression);

        // Act
        // Removing an argument makes the reload create the subject again.
        await fixture.UpdatePageAsync(page, content.Replace("Count=1", "Name=New"));
        var secondLeaf = Flatten(page.Children.Values).OfType<TestLeaf>().Single();
        var readsAfter = GetReads(expression);
        secondLeaf.Count = 99;

        // Assert
        Assert.Same(expression, FindExpression(page.Children.Values, "leaf/Count"));
        Assert.Equal("99", expression.GetText(timeZone: null, FixedPermissions.Unrestricted));
        Assert.Contains(readsBefore, read => !Equals(read.Value, read.Key.Metadata.GetValue!(read.Key.Subject)));
        Assert.Contains(new PropertyReference(secondLeaf, nameof(TestLeaf.Count)), readsAfter);
    }

    [Fact]
    public async Task WhenNamedSubjectIsReplacedOnReload_ThenItsNameGivesTheNewSubjectAsSoonAsTheChildrenChange()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        const string content = $":: {Namespace}.TestLeaf#leaf {{0}}\n::\n\nTop {{{{{{{{ leaf/Name }}}}}}}}\n";
        var page = await fixture.AddPageAsync("page.md", string.Format(content, "Count=1 Name=Old"));
        var expression = FindExpression(page.Children.Values, "leaf/Name");
        var texts = new List<string>();
        ((INotifyPropertyChanged)page).PropertyChanged += (_, arguments) =>
        {
            // This change renders the page, and nothing would render it again after it.
            if (arguments.PropertyName == nameof(MarkdownFile.Children))
            {
                texts.Add(expression.GetText(timeZone: null, FixedPermissions.Unrestricted));
            }
        };

        // Act
        // Removing an argument makes the reload create the subject again.
        await fixture.UpdatePageAsync(page, string.Format(content, "Name=New"));

        // Assert
        Assert.Equal("New", Assert.Single(texts));
    }

    [Fact]
    public async Task WhenFileNameContainsBraces_ThenAnExpressionReachesItWithPercentEncodedSegments()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        await fixture.AddPageAsync("a{b}.md", "---\ntitle: Braces\n---\n\ntext");

        // Act
        var page = await fixture.AddPageAsync("page.md", "Title: {{ ../a%7Bb%7D.md/Title }}");

        // Assert
        Assert.Equal("Braces", FindExpression(page.Children.Values, "../a%7Bb%7D.md/Title").GetText(timeZone: null, FixedPermissions.Unrestricted));
    }

    [Fact]
    public async Task WhenFileNameContainsASpace_ThenAnExpressionWrittenWithTheSpaceStillReachesIt()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        await fixture.AddPageAsync("a b.md", "---\ntitle: Space\n---\n\ntext");

        // Act
        var page = await fixture.AddPageAsync("page.md", "Title: {{ ../a b.md/Title }}");

        // Assert
        Assert.Equal("Space", FindExpression(page.Children.Values, "../a b.md/Title").GetText(timeZone: null, FixedPermissions.Unrestricted));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenSlotContentWasEvaluatedBeforeItsPageWasReachable_ThenAReadStillReturnsTheCurrentValue(bool parseBeforeAttach)
    {
        // Arrange
        // The serializer creates the panel with the context, so what is put into its slots is attached and
        // evaluated at once, before the panel is on the page. With parseBeforeAttach the page itself has no
        // context yet at that moment. The dependencies recorded then are not those of the page scope, so a
        // change is not notified for these values. A read runs the getter and is what this test pins.
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await AddPageAsync(fixture, $$$"""
            :: {{{Namespace}}}.TestPanel#panel
            ::: {{{Namespace}}}.TestReference#byPath Path=../later.md
            :::

            ::: {{{Namespace}}}.TestReference#byName Path=leaf
            :::

            ::: {{{Namespace}}}.TestLeaf#leaf Count=1
            :::

            Nested {{ leaf/Count }}
            ::
            """, parseBeforeAttach);
        var leaf = Flatten(page.Children.Values).OfType<TestLeaf>().Single();

        // Act
        var later = await fixture.AddPageAsync("later.md", "later");
        leaf.Count = 5;

        // Assert
        Assert.Same(later, FindReference(page, "byPath").Resolved);
        Assert.Same(leaf, FindReference(page, "byName").Resolved);
        Assert.Equal("5", FindExpression(page.Children.Values, "leaf/Count").GetText(timeZone: null, FixedPermissions.Unrestricted));
    }

    [Fact]
    public async Task WhenTargetOfAnAbsolutePathAppearsAfterThePageWasParsed_ThenTheVersionOfThePathsChangesAndTheTextFollows()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", "Title: {{ /later.md/Title }}");
        var expression = FindExpression(page.Children.Values, "/later.md/Title");
        var pathResolver = fixture.Services.GetRequiredService<SubjectPathResolver>();
        var pathsVersionBefore = pathResolver.PathsVersion;
        Assert.Equal(string.Empty, expression.GetText(timeZone: null, FixedPermissions.Unrestricted));

        // Act
        await fixture.AddPageAsync("later.md", "---\ntitle: Later\n---\n\ntext");

        // Assert: a render reads the version of the paths and then the text, so it renders again.
        Assert.NotEqual(pathsVersionBefore, pathResolver.PathsVersion);
        Assert.Equal("Later", expression.GetText(timeZone: null, FixedPermissions.Unrestricted));
    }
}
