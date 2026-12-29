using System.Reactive.Concurrency;
using System.Reactive.Linq;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;

namespace HomeBlaze.Storage.Tests.Pages;

public class MarkdownReadAccessTests
{
    private static readonly string Namespace = typeof(TestMeter).Namespace!;

    private static async Task<(MarkdownPageFixture Fixture, MarkdownFile Page)> AddPageAsync(string text)
    {
        var fixture = await MarkdownPageFixture.CreateWithWidgetsAndSamplesAsync();
        var page = await fixture.AddPageAsync("page.md", $$$"""
            :: {{{Namespace}}}.TestMeter#meter Power=1234.5 IsOn=true
            ::

            :: HomeBlaze.Components.ValueMap#busy
            ::: Case When="subject/IsOn and value > 1000" Text="busy at {{ value }}"
            ::

            {{{text}}}
            """);

        return (fixture, page);
    }

    private static string GetLastLine(string? content) => content!.TrimEnd().Split('\n')[^1];

    private static RegisteredSubject GetMeter(MarkdownFile page) =>
        page.Children.Values.OfType<TestMeter>().Single().TryGetRegisteredSubject()!;

    private static TestUserPermissions CannotRead(params RegisteredSubjectProperty[] members) => new() { CannotRead = [.. members] };

    private static MethodMetadata GetReadEvaluatedContent(MarkdownFile page) =>
        (MethodMetadata)page.TryGetRegisteredSubject()!.TryGetProperty(nameof(MarkdownFile.ReadEvaluatedContent))!.GetValue()!;

    [Fact]
    public async Task WhenTheReaderMayReadEveryProperty_ThenTheExpressionIsRendered()
    {
        // Arrange
        var (_, page) = await AddPageAsync("Power: {{ meter/Power }}");

        // Act
        var evaluated = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("Power: 1.23 kW", GetLastLine(evaluated));
    }

    [Fact]
    public async Task WhenThePageIsReadAsAMethodWithPermissionsThatDenyAll_ThenItsExpressionsRenderEmpty()
    {
        // Arrange
        var (_, page) = await AddPageAsync("Power: [{{ meter/Power }}]");
        var method = GetReadEvaluatedContent(page);
        using var services = new ServiceCollection().AddSingleton<IUserPermissions>(FixedPermissions.DenyAll).BuildServiceProvider();

        // Act
        var evaluated = (string?)await method.InvokeAsync([null], services, CancellationToken.None);

        // Assert
        Assert.Equal("Power: []", GetLastLine(evaluated));
    }

    [Fact]
    public async Task WhenThePageIsReadAsAMethod_ThenThePermissionsOfTheServicesDecide()
    {
        // Arrange
        var (_, page) = await AddPageAsync("Power: [{{ meter/Power }}], on: [{{ meter/IsOn }}]");
        var method = GetReadEvaluatedContent(page);
        using var services = new ServiceCollection()
            .AddSingleton<IUserPermissions>(CannotRead(GetMeter(page).TryGetProperty(nameof(TestMeter.Power))!))
            .BuildServiceProvider();

        // Act
        var evaluated = (string?)await method.InvokeAsync([null], services, CancellationToken.None);

        // Assert
        Assert.Equal("Power: [], on: [Yes]", GetLastLine(evaluated));
    }

    [Fact]
    public async Task WhenTheReaderMayNotReadTheProperty_ThenTheExpressionRendersEmpty()
    {
        // Arrange
        var (_, page) = await AddPageAsync("Power: {{ meter/Power }}, on: {{ meter/IsOn }}");
        var permissions = CannotRead(GetMeter(page).TryGetProperty(nameof(TestMeter.Power))!);

        // Act
        var evaluated = page.ReadEvaluatedContent(permissions);

        // Assert
        Assert.Equal("Power: , on: Yes", GetLastLine(evaluated));
    }

    [Fact]
    public async Task WhenTheReaderMayNotReadTheProperty_ThenItsSourcePathIsLeftOut()
    {
        // Arrange
        var (_, page) = await AddPageAsync("Power: {{ meter/Power }}, on: {{ meter/IsOn }}");
        var permissions = CannotRead(GetMeter(page).TryGetProperty(nameof(TestMeter.Power))!);

        // Act
        var evaluated = page.ReadEvaluatedContent(permissions, includeSourcePaths: true);
        var evaluatedUnrestricted = page.ReadEvaluatedContent(FixedPermissions.Unrestricted, includeSourcePaths: true);

        // Assert
        Assert.Equal("Power: , on: Yes (/page.md/meter/IsOn)", GetLastLine(evaluated));
        Assert.Equal("Power: 1.23 kW (/page.md/meter/Power), on: Yes (/page.md/meter/IsOn)", GetLastLine(evaluatedUnrestricted));
    }

    [Fact]
    public async Task WhenTheReaderMayNotReadAPropertyThatAValueMapReads_ThenTheCaseDoesNotSeeIt()
    {
        // Arrange
        var (_, page) = await AddPageAsync("State: {{ meter/Power | map:busy }}");
        var permissions = CannotRead(GetMeter(page).TryGetProperty(nameof(TestMeter.IsOn))!);

        // Act
        var evaluated = page.ReadEvaluatedContent(permissions);
        var evaluatedUnrestricted = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("State: 1.23 kW", GetLastLine(evaluated));
        Assert.Equal("State: busy at 1.23 kW", GetLastLine(evaluatedUnrestricted));
    }

    [Fact]
    public async Task WhenTheReaderMayReadNoMemberOfAValueMap_ThenTheMapReadsAsMissing()
    {
        // Arrange
        var (_, page) = await AddPageAsync("State: {{ meter/Power | map:busy }}, other: {{ meter/Power | map:missing }}");
        var map = page.Children.Values.OfType<ValueMap>().Single();
        var permissions = CannotRead([.. map.TryGetRegisteredSubject()!.Properties]);

        // Act
        var evaluated = page.ReadEvaluatedContent(permissions);
        var evaluatedUnrestricted = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("State: Cannot resolve map: busy, other: Cannot resolve map: missing", GetLastLine(evaluated));
        Assert.Equal("State: busy at 1.23 kW, other: Cannot resolve map: missing", GetLastLine(evaluatedUnrestricted));
    }

    [Theory]
    [InlineData("Text {{ meter/Power | raw }}.")]
    [InlineData("<b title=\"Power {{ meter/Power | raw }}\">Text</b>")]
    [InlineData("<p>Never closed {{ meter/Power | raw }}")]
    public async Task WhenTwoViewersShareTheBlocksOfAPage_ThenEachIsShownOnlyTheValuesItMayRead(string content)
    {
        // Arrange
        var (_, page) = await AddPageAsync(content);

        // Act
        var segments = MarkdownMarkup.GetRenderSegments(page.Children);
        var (readable, readableFrames) = Show(FixedPermissions.Unrestricted);
        var (hidden, hiddenFrames) = Show(FixedPermissions.DenyAll);

        // Assert
        Assert.Contains("1234.5", readable);
        Assert.DoesNotContain("1234.5", hidden);
        Assert.DoesNotContain("1234.5", hiddenFrames);
        Assert.Equal(readableFrames.Length == 0, segments.All(segment => segment.Frames.IsDefault));

        (string Markup, string Frames) Show(IUserPermissions permissions)
        {
            var values = new MarkdownPathValues();
            return (
                string.Concat(segments.Select(segment => segment.GetMarkup(null, permissions, values))),
                string.Concat(segments.Where(segment => !segment.Frames.IsDefault).SelectMany(segment => segment.Frames)
                    .Where(frame => !frame.Parts.IsDefault).Select(frame => frame.GetText(null, permissions, values))));
        }
    }

    [Fact]
    public async Task WhenTheViewerMayNotReadTheProperty_ThenTheShownTextStaysEmptyAfterTheValueChanges()
    {
        // Arrange
        var (_, page) = await AddPageAsync("{{ meter/Power }}");
        var expression = page.Children.Values.OfType<RenderExpression>().Single();
        var meter = page.Children.Values.OfType<TestMeter>().Single();

        // Act
        meter.Power = 10m;
        var text = expression.GetText(null, FixedPermissions.DenyAll);
        var unrestrictedText = expression.GetText(null, FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal(string.Empty, text);
        Assert.Equal("10 W", unrestrictedText);
    }

    [Fact]
    public async Task WhenAnExpressionNamesAnotherExpressionOfThePage_ThenItShowsNoValueThatTheViewerMayNotRead()
    {
        // Arrange
        var (fixture, page) = await AddPageAsync("Power: [{{ meter/Power }}]");
        var expressionKey = page.Children.Single(child => child.Value is RenderExpression).Key;
        await fixture.UpdatePageAsync(page, await fixture.ReadAsync("page.md") + $"\n\nProbe: [{{{{ ./{expressionKey}/Value }}}}]\n");
        Assert.Equal(expressionKey, page.Children.First(child => child.Value is RenderExpression).Key);
        var permissions = CannotRead(GetMeter(page).TryGetProperty(nameof(TestMeter.Power))!);

        // Act
        var evaluated = page.ReadEvaluatedContent(permissions);
        var evaluatedUnrestricted = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("Probe: []", GetLastLine(evaluated));
        Assert.Equal("Probe: []", GetLastLine(evaluatedUnrestricted));
    }

    [Fact]
    public async Task WhenAnExpressionNamesAWidget_ThenItShowsNoSubjectThatTheViewerMayNotSee()
    {
        // Arrange
        var (_, page) = await AddPageAsync("""
            :: HomeBlaze.Components.Widget#widget Path=meter
            ::

            Subject: [{{ widget/ResolvedSubject }}]
            """);
        var permissions = new TestUserPermissions { NotReadable = [page.Children.Values.OfType<TestMeter>().Single()] };

        // Act
        var evaluated = page.ReadEvaluatedContent(permissions);
        var evaluatedUnrestricted = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("Subject: []", GetLastLine(evaluated));
        Assert.Equal("Subject: []", GetLastLine(evaluatedUnrestricted));
    }

    [Fact]
    public async Task WhenTheRolesDenyReadingThePropertyThatHoldsTheSubject_ThenItsReadablePropertyRendersEmpty()
    {
        // Arrange
        var (fixture, page) = await AddPageAsync("Power: [{{ meter/Power }}]");
        var pathProvider = new DefaultPathProvider('/');
        var meter = page.Children.Values.OfType<TestMeter>().Single().TryGetRegisteredSubject()!;
        var power = meter.TryGetProperty(nameof(TestMeter.Power))!;
        var holdingPath = meter.Parents[0].Property.TryGetPath(pathProvider, fixture.Storage)!;
        var role = new AuthorizationRole
        {
            Name = "no-blocks",
            Allow = [new PermissionRule { Actions = [PermissionAction.Read] }],
            Deny = [new PermissionRule { Paths = [holdingPath], Actions = [PermissionAction.Read] }]
        };
        var context = ((IInterceptorSubject)fixture.Storage).Context;
        new Authorization.Authorization(context).ReplaceRoles([role]);
        using var service = new AuthorizationService(context, () => fixture.Storage);
        var permissions = PrincipalPermissions.Create(service, [role.Name], PrincipalKind.Person, isAdministrator: false);

        // Act
        var evaluated = page.ReadEvaluatedContent(permissions, includeSourcePaths: true);

        // Assert
        Assert.True(permissions.Principal.Policy.CanRead(power));
        Assert.False(permissions.CanRead(meter));
        Assert.Equal("Power: []", GetLastLine(evaluated));
    }

    [Fact]
    public async Task WhenTheMapIsNotShownAlthoughItsMembersAreReadable_ThenTheMapReadsAsMissing()
    {
        // Arrange
        var (_, page) = await AddPageAsync("State: {{ meter/Power | map:busy }}");
        var map = page.Children.Values.OfType<ValueMap>().Single();
        var permissions = new TestUserPermissions { NotReadable = [map] };

        // Act
        var evaluated = page.ReadEvaluatedContent(permissions);

        // Assert
        Assert.Equal("State: Cannot resolve map: busy", GetLastLine(evaluated));
    }

    [Fact]
    public async Task WhenTheReaderMayNotReadThePropertyThatHoldsABlock_ThenAPathThroughItRendersEmptyAlsoWhenTheBlockIsShown()
    {
        // Arrange
        var (_, page) = await AddPageAsync("Absolute: [{{ /page.md/meter/Power }}], named: [{{ meter/Power }}]");
        var meter = page.Children.Values.OfType<TestMeter>().Single().TryGetRegisteredSubject()!;
        var holdingMember = meter.Parents[0].Property;
        var permissions = CannotRead(holdingMember);

        // Act
        var evaluated = page.ReadEvaluatedContent(permissions);
        var evaluatedUnrestricted = page.ReadEvaluatedContent(FixedPermissions.Unrestricted);

        // Assert
        Assert.Equal("Absolute: [], named: []", GetLastLine(evaluated));
        Assert.Equal("Absolute: [1.23 kW], named: [1.23 kW]", GetLastLine(evaluatedUnrestricted));
    }

    [Fact]
    public async Task WhenTheMapOfAWidgetIsNotShownIsHeldByAHiddenMemberOrHasNoReadableMember_ThenItReadsAsAMissingMap()
    {
        // Arrange
        var (fixture, page) = await AddPageAsync("Text");
        var resolver = fixture.Services.GetRequiredService<SubjectPathResolver>();
        var map = page.Children.Values.OfType<ValueMap>().Single();
        var holdingMember = map.TryGetRegisteredSubject()!.Parents[0].Property;
        var notShown = new TestUserPermissions { NotReadable = [map] };
        var heldByHiddenMember = CannotRead(holdingMember);
        var noReadableMember = CannotRead([.. map.TryGetRegisteredSubject()!.Properties]);

        // Act
        var shown = ValueReader.Read(resolver, page, "meter/Power", "busy", null, FixedPermissions.Unrestricted);
        var readings = new[] { notShown, heldByHiddenMember, noReadableMember }
            .Select(permissions => (
                Hidden: ValueReader.Read(resolver, page, "meter/Power", "busy", null, permissions),
                Missing: ValueReader.Read(resolver, page, "meter/Power", "missing", null, permissions)))
            .ToArray();

        // Assert
        Assert.Null(shown.MapError);
        Assert.Equal("busy at 1.23 kW", shown.Text);
        Assert.All(readings, reading =>
        {
            Assert.Equal("Cannot resolve map: busy", reading.Hidden.MapError);
            Assert.Equal(reading.Missing.Text, reading.Hidden.Text);
        });
    }
}
