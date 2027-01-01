using System.Runtime.CompilerServices;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Xunit;
using static HomeBlaze.Storage.Tests.Pages.CalculatedValuePages;

namespace HomeBlaze.Storage.Tests.Pages;

public class CalculatedValueLeakTests
{
    private const int Rounds = 20;

    [Fact]
    public async Task WhenAPageIsReloadedAndRemoved_ThenItsValuesAndTextAreCollected()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        var meter = new TestMeter { Power = 100 };
        SetChild(fixture, "Meter", meter);
        var view = new MarkdownPathValues();
        var references = new List<WeakReference>();
        var page = await fixture.AddPageAsync("page.md", CreateContent(0));
        View(page, view, references);

        // Act
        for (var round = 1; round < Rounds; round++)
        {
            await fixture.UpdatePageAsync(page, CreateContent(round));
            meter.Power = round;
            Assert.Contains($"[{2 * round + round}]", View(page, view, references));
        }

        references.Add(new WeakReference(page));
        page = null;
        view.Clear();
        SetChild(fixture, "page.md", null);

        // The answers remembered for an older graph are dropped by the next read, whatever it reads.
        var readPermissions = UnattendedReadPermissions.For(fixture.Services.GetRequiredService<AuthorizationService>());
        Assert.True(readPermissions.CanRead(meter.TryGetRegisteredSubject()!));

        // Assert
        await AssertCollectedAsync(references);
        GC.KeepAlive(fixture);
    }

    [Fact]
    public async Task WhenASourceIsReplacedAndRemoved_ThenTheValueFollowsAndTheOldSourcesAreCollected()
    {
        // Arrange
        var fixture = await CreateFixtureAsync();
        var view = new MarkdownPathValues();
        var references = new List<WeakReference>();
        ReplaceMeter(fixture, 1, references);
        var page = await fixture.AddPageAsync("page.md", CreateContent(0));
        Assert.Contains("[2]", View(page, view));

        // Act & Assert: each source that replaces another one is shown at once
        for (var round = 2; round < Rounds; round++)
        {
            ReplaceMeter(fixture, round, references);
            Assert.Contains($"[{2 * round}]", View(page, view));
        }

        SetChild(fixture, "Meter", null);
        Assert.Null(FindValue(page, "double").Value);
        Assert.Contains("[]", View(page, view));
        await AssertCollectedAsync(references);
        GC.KeepAlive(page);
        GC.KeepAlive(view);
        GC.KeepAlive(fixture);
    }

    [Fact]
    public async Task WhenTextIsKeptOverReloads_ThenItDoesNotKeepTheEarlierVersionsOfThePage()
    {
        // Arrange: a page without blocks, because a block that is kept keeps the page text it was last read from.
        var fixture = await CreateFixtureAsync();
        var references = new List<WeakReference>();
        var page = await fixture.AddPageAsync("page.md", CreateText(0));
        var firstItems = page.Children.Items;

        // Act
        for (var round = 1; round < Rounds; round++)
        {
            AddVersion(page, references);
            await fixture.UpdatePageAsync(page, CreateText(round));
        }

        // Assert
        Assert.Equal(5, firstItems.Length);
        Assert.Equal(firstItems.Skip(1), page.Children.Items.Skip(1));
        await AssertCollectedAsync(references);
        GC.KeepAlive(page);
        GC.KeepAlive(fixture);

        static string CreateText(int round) => $"Changed {round}.\n\nKept **text** {{{{ /Meter/Power }}}} end.\n\n- Kept item\n";
    }

    private static string CreateContent(int round) => string.Join(
        "\n",
        Calculate("double", "/Meter/Power * 2"),
        Calculate("sum", $"double/Value + {round}"),
        $"<p>{round} [{{{{ sum/Value }}}}] {{{{ /Meter/Power }}}}</p>");

    // Not inlined, like the others below, so that no local of the caller keeps an instance alive.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string View(MarkdownFile page, MarkdownPathValues view, List<WeakReference>? references = null)
    {
        view.Clear();
        references?.AddRange([
            new WeakReference(page.Children),
            .. page.Children.Items.Select(static item => new WeakReference(item)),
            new WeakReference(FindValue(page, "double")),
            new WeakReference(FindValue(page, "sum"))]);

        return string.Concat(MarkdownMarkup.GetRenderSegments(page.Children).Select(segment => segment.GetMarkup(null, FixedPermissions.Unrestricted, view)));
    }

    // The text of the page as last read, which its syntax tree holds too.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddVersion(MarkdownFile page, List<WeakReference> references) =>
        references.Add(new WeakReference(page.Content));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReplaceMeter(MarkdownPageFixture fixture, int power, List<WeakReference> references)
    {
        var meter = new TestMeter { Power = power };
        references.Add(new WeakReference(meter));
        SetChild(fixture, "Meter", meter);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SetChild(MarkdownPageFixture fixture, string name, IInterceptorSubject? subject)
    {
        var children = new Dictionary<string, IInterceptorSubject>(fixture.Storage.Children);
        children.Remove(name);
        if (subject is not null)
        {
            children.Add(name, subject);
        }

        fixture.Storage.Children = children;
    }

    private static Task AssertCollectedAsync(List<WeakReference> references) =>
        AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                return references.TrueForAll(static reference => !reference.IsAlive);
            },
            message: "An instance that is no longer in the graph is still referenced.");
}
