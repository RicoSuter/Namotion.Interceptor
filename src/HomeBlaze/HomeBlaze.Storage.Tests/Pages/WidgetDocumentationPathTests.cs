using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Components;
using HomeBlaze.Services;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Display;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Pages;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Expressions;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Storage.Tests.Pages;

/// <summary>
/// Loads the widget reference with the folder around it, as the application loads it, so that the paths of its
/// samples that start at the folder of a page, such as <c>../Pump</c>, are followed as well. A sample alone cannot
/// say whether such a path is right, see <see cref="DocumentationSamplesTests"/>.
/// </summary>
public class WidgetDocumentationPathTests : IClassFixture<AdministrationFolderFixture>
{
    private readonly DocumentationFolderFixture _folder;

    public WidgetDocumentationPathTests(AdministrationFolderFixture fixture)
    {
        _folder = fixture.Folder;
    }

    public static TheoryData<string> Pages() => WidgetDocumentation.GetPagePaths();

    [Theory]
    [MemberData(nameof(Pages))]
    public void WhenPageIsLoadedWithItsFolder_ThenEveryExpressionLeadsToAProperty(string pagePath)
    {
        // Arrange
        var resolver = _folder.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var page = _folder.FindPage(pagePath);

        // Assert
        var expressions = DocumentationFolderFixture.FindSubjects(page).OfType<RenderExpression>().ToList();
        var expressionsWithAnError = expressions
            .Where(expression => expression.Error is not null)
            .Select(expression => $"{pagePath}: the expression '{expression.Text}' does not parse: {expression.Error}");
        Assert.Empty(expressionsWithAnError);

        var pathsToNothing = expressions
            .SelectMany(expression => MarkdownExpressions.Parse(expression.Text, out _)!.Paths)
            .Where(path => resolver.ResolveScopedProperty(path, PathStyle.Canonical, page, FixedPermissions.Unrestricted) is null);

        Assert.Empty(pathsToNothing);
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void WhenPageIsLoadedWithItsFolder_ThenEveryPathOfAWidgetLeadsToItsTarget(string pagePath)
    {
        // Arrange
        var resolver = _folder.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var page = _folder.FindPage(pagePath);

        // Assert
        var pathsToNothing = DocumentationFolderFixture.FindSubjects(page)
            .SelectMany(subject => FindPaths(subject)
                .Where(path => path.Text != WidgetDocumentation.PathToNothing && !LeadsToTarget(path, subject, resolver))
                .Select(path => $"{subject.GetType().Name}.{path.PropertyName}={path.Text}"));

        Assert.Empty(pathsToNothing);
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public void WhenPageIsLoadedWithItsFolder_ThenEveryTemplateArgumentPassesTheCheckOfItsHostAndItsPathsLeadToAProperty(string pagePath)
    {
        // Arrange
        var resolver = _folder.Services.GetRequiredService<SubjectPathResolver>();

        // Act
        var page = _folder.FindPage(pagePath);

        // Assert: a variable is bound by the widget from its Path, every other path resolves from the widget like the paths of the page
        var mistakes = DocumentationFolderFixture.FindSubjects(page)
            .SelectMany(subject => FindTemplates(subject).SelectMany(template => FindMistakes(template, subject, resolver)));

        Assert.Empty(mistakes);
    }

    private static IEnumerable<(string PropertyName, string Text)> FindTemplates(IInterceptorSubject subject)
    {
        foreach (var property in subject.TryGetRegisteredSubject()!.Properties)
        {
            if (property.ReflectionAttributes.OfType<TextTemplateAttribute>().Any() &&
                property.GetValue() is string { Length: > 0 } text &&
                text.Contains("{{", StringComparison.Ordinal))
            {
                yield return (property.Name, text);
            }
        }
    }

    private static IEnumerable<string> FindMistakes(
        (string PropertyName, string Text) template, IInterceptorSubject subject, SubjectPathResolver resolver)
    {
        var name = $"{subject.GetType().Name}.{template.PropertyName}={template.Text}";
        if (!TextTemplate.TryParse(template.Text, ExpressionDisplay.PathSeparator, out var parsed, out var error))
        {
            yield return $"{name}: {error}";
            yield break;
        }

        // The use of the host, as its render checks the expressions
        var use = subject is Card ? ExpressionUse.WidgetTextWithoutPath
            : subject is ValueMapCase ? ExpressionUse.CaseText
            : ExpressionUse.WidgetText;

        // What the widget binds to 'subject' depends on the widget that applies the map, so that a case is not followed.
        var boundSubject = subject is Card or ValueMapCase ? null : ValueBinding.FromPath(resolver, subject, GetPath(subject), FixedPermissions.Unrestricted).Subject;

        foreach (var expression in parsed.Expressions)
        {
            if (ExpressionDisplay.Check(expression, use) is { } mistake)
            {
                yield return $"{name}: {mistake}";
                continue;
            }

            foreach (var path in expression.Paths)
            {
                if (ExpressionVariables.TryGetVariable(path, ExpressionDisplay.PathSeparator, out var variable))
                {
                    if (variable == ExpressionVariables.Subject && subject is not (Card or ValueMapCase) &&
                        path.StartsWith("subject/", StringComparison.Ordinal))
                    {
                        if (boundSubject is null)
                        {
                            yield return $"{name}: the path '{path}' needs a subject, and the Path of the widget leads to none";
                        }
                        else if (resolver.ResolveReadablePropertyFrom(path["subject/".Length..], boundSubject, FixedPermissions.Unrestricted) is null)
                        {
                            yield return $"{name}: the path '{path}' leads to no property of the subject of the Path";
                        }
                    }
                }
                else if (resolver.ResolveScopedProperty(path, PathStyle.Canonical, subject, FixedPermissions.Unrestricted) is null)
                {
                    yield return $"{name}: the path '{path}' leads to no property";
                }
            }
        }
    }

    private static string? GetPath(IInterceptorSubject subject) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty("Path")?.GetValue() as string;

    /// <summary>
    /// Gets the paths that the subject holds: the path of a <see cref="Widget"/>, which leads to any subject, and
    /// every property marked with <see cref="SubjectPathAttribute"/>, which says where its path leads.
    /// </summary>
    private static IEnumerable<WidgetPath> FindPaths(IInterceptorSubject subject)
    {
        if (subject is Widget widget)
        {
            yield return new WidgetPath(nameof(Widget.Path), widget.Path, typeof(IInterceptorSubject));
            yield break;
        }

        foreach (var property in subject.TryGetRegisteredSubject()!.Properties)
        {
            if (property.ReflectionAttributes.OfType<SubjectPathAttribute>().FirstOrDefault() is { } attribute &&
                property.GetValue() is string { Length: > 0 } path)
            {
                yield return new WidgetPath(property.Name, path, attribute.SubjectType);
            }
        }
    }

    // The widgets that show the value of their path, and so may lead it to a subject when they have a Map.
    private static readonly HashSet<Type> ValueWidgets = [typeof(ValueTile), typeof(ValueRow), typeof(Indicator)];

    // The same lookups as the widgets do: a path without a subject type ends at a property. With a Map a value widget
    // may also end at a subject, which the cases of the map read as 'subject'.
    private static bool LeadsToTarget(WidgetPath path, IInterceptorSubject subject, SubjectPathResolver resolver) =>
        path.SubjectType is null
            ? resolver.ResolveScopedProperty(path.Text, PathStyle.Canonical, subject, FixedPermissions.Unrestricted) is not null ||
              (ValueWidgets.Contains(subject.GetType()) && HasMap(subject) && resolver.ResolveScopedSubject(path.Text, PathStyle.Canonical, subject, FixedPermissions.Unrestricted) is not null)
            : path.SubjectType.IsInstanceOfType(resolver.ResolveScopedSubject(path.Text, PathStyle.Canonical, subject, FixedPermissions.Unrestricted));

    private static bool HasMap(IInterceptorSubject subject) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty("Map")?.GetValue() is string { Length: > 0 };

    /// <summary>A path that a widget holds. <see cref="SubjectType"/> is null for a path to a property.</summary>
    private readonly record struct WidgetPath(string PropertyName, string Text, Type? SubjectType);
}
