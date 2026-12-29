using System.ComponentModel;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Pages;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Storage.Tests.Pages;

/// <summary>The text and the expressions of a page are items of its content, and only its widgets are in the object graph.</summary>
public class MarkdownContentTests
{
    private static readonly string Page = $$$"""
        First.

        :: {{{typeof(TestPanel).FullName}}}#panel
        Inside {{ Title }}.

        ::: {{{typeof(TestMeter).FullName}}}#meter Power=1
        :::
        ::

        Last {{ Title }}.
        """;

    private static MarkdownFragment GetPanelContent(MarkdownFile page) =>
        Assert.IsType<MarkdownFragment>(Assert.IsType<TestPanel>(((IPathScope)page).TryGetNamedSubject("panel")).Content);

    [Fact]
    public async Task WhenAPageHasTextAndExpressions_ThenOnlyItsWidgetsAreInTheGraph()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var registry = fixture.Services.GetRequiredService<IInterceptorSubjectContext>().GetService<ISubjectRegistry>();
        var subjectsBefore = registry.KnownSubjects.Keys.ToHashSet();

        // Act
        var page = await fixture.AddPageAsync("page.md", Page);

        // Assert
        var content = GetPanelContent(page);
        Assert.Equal(["panel"], page.Children.Keys);
        Assert.Equal(["meter"], content.Children.Keys);
        Assert.Contains(page.Children.Items, item => item is RenderExpression);
        Assert.Contains(content.Children.Items, item => item is RenderExpression);
        Assert.Equal(
            new HashSet<IInterceptorSubject> { page, page.Children["panel"], content, content.Children["meter"] },
            registry.KnownSubjects.Keys.Except(subjectsBefore).ToHashSet());
    }

    [Fact]
    public async Task WhenOnlyTheTextOfASlotChanges_ThenItsContentIsPublishedAndItsWidgetsStay()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", Page);
        var content = GetPanelContent(page);
        var meter = content.Children["meter"];
        var changes = 0;
        ((INotifyPropertyChanged)content).PropertyChanged += (_, _) => changes++;

        // Act
        await fixture.UpdatePageAsync(page, Page.Replace("First.", "Changed."));
        var changesForOtherText = changes;
        await fixture.UpdatePageAsync(page, Page.Replace("Inside", "Changed"));

        // Assert
        Assert.Equal(0, changesForOtherText);
        Assert.Equal(1, changes);
        Assert.Same(content, GetPanelContent(page));
        Assert.Same(meter, content.Children["meter"]);
        Assert.Contains("Changed", MarkdownPageFixture.Html(content.Children));
    }

    [Fact]
    public async Task WhenOtherTextOfThePageChanges_ThenTheItemsThatDidNotChangeAreKept()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var page = await fixture.AddPageAsync("page.md", Page);
        var before = page.Children.Items;

        // Act
        await fixture.UpdatePageAsync(page, Page.Replace("First.", "Changed."));

        // Assert
        Assert.Equal([false, true, true, true, true], page.Children.Items.Select((item, index) => ReferenceEquals(item, before[index])));
    }

    [Fact]
    public async Task WhenAPageIsRemoved_ThenItIsReleasedWithItsText()
    {
        // Arrange
        var fixture = await MarkdownPageFixture.CreateAsync();
        var references = await AddPageAndGetReferencesAsync(fixture);

        // Act
        fixture.Storage.Children = new Dictionary<string, IInterceptorSubject>();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() =>
        {
            GC.Collect();
            return references.TrueForAll(reference => !reference.IsAlive);
        });
    }

    // A method of its own, so that no local of the test keeps the page.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<List<WeakReference>> AddPageAndGetReferencesAsync(MarkdownPageFixture fixture)
    {
        var page = await fixture.AddPageAsync("page.md", Page);
        foreach (var segment in MarkdownMarkup.GetRenderSegments(page.Children))
        {
            segment.GetMarkup(null);
        }

        return [new WeakReference(page), .. page.Children.Items.Select(item => new WeakReference(item))];
    }
}
