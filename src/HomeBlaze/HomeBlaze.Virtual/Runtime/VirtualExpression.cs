using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Security;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Expressions;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>Parses, resolves and evaluates the expressions and paths of virtual properties.</summary>
public static class VirtualExpression
{
    /// <summary>
    /// Parses the expression of a virtual property: paths divided by <c>/</c>, no variables, no pipes.
    /// </summary>
    public static bool TryParse(string text, [NotNullWhen(true)] out ParsedExpression? expression, [NotNullWhen(false)] out string? error)
    {
        if (!ParsedExpression.TryParse(text, SubjectPathResolver.Separator, ImmutableArray<string>.Empty, out expression, out error))
        {
            return false;
        }

        if (expression.Pipes.Length > 0)
        {
            expression = null;
            error = "Pipes are not supported in a virtual property.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Evaluates an expression with its paths resolved from <paramref name="scope"/> and read with <paramref name="permissions"/>;
    /// a path they do not read is missing.
    /// </summary>
    public static ExpressionValue Evaluate(ParsedExpression expression, SubjectPathResolver resolver, IInterceptorSubject scope, IUserPermissions permissions)
    {
        var context = new VirtualExpressionContext(resolver, scope, permissions);
        return expression.EvaluateWithoutPipes(ref context);
    }

    /// <summary>
    /// Gets whether a binding can target the property: it is displayable (no secret and not excluded from expressions), has a
    /// public setter, holds no subjects and is no configuration property, which only the configuration of its subject sets, and
    /// does not belong to a subject that <see cref="IHiddenFromConnectors"/> marks as access control. It checks no permission:
    /// <see cref="ResolveProperty"/> does.
    /// </summary>
    public static bool CanBind(RegisteredSubjectProperty property)
    {
        if (property.Parent.Subject is IHiddenFromConnectors)
        {
            return false;
        }

        return property.IsDisplayable() && property.HasPublicSetter && !property.CanContainSubjects && !property.IsConfigurationProperty();
    }

    /// <summary>
    /// Resolves the property a path leads to: a property of <paramref name="scope"/> for a name without
    /// <c>/</c>, otherwise relative to it, upwards with <c>../</c>, or from the root with a leading <c>/</c>. A secret or
    /// a property excluded from expressions or one that <paramref name="permissions"/> do not read is not readable. Null for a path that leads nowhere or is malformed.
    /// </summary>
    public static RegisteredSubjectProperty? ResolveProperty(SubjectPathResolver resolver, string path, IInterceptorSubject scope, IUserPermissions permissions)
    {
        var separator = path.LastIndexOf(SubjectPathResolver.Separator);
        var name = separator < 0 ? path : path[(separator + 1)..];
        if (name.Length == 0)
        {
            return null;
        }

        try
        {
            // Sources are read as trusted configuration, under the system rules of non-human principals.
            var subject = separator < 0 ? scope : resolver.ResolveSubject(path[..(separator + 1)], PathStyle.Canonical, scope, permissions);
            if (subject?.TryGetRegisteredSubject()?.TryGetProperty(name) is not { } property || !property.IsDisplayable())
            {
                return null;
            }

            if (permissions.CanRead(property))
            {
                return property;
            }

            // As the resolver does: the getter of a virtual property that is refused depends on the version of the paths,
            // and asks again after it read the version, so that it misses no change in between.
            _ = resolver.PathsVersion;
            return permissions.CanRead(property) ? property : null;
        }
        catch (Exception)
        {
            // A path is written by the user, and a malformed one must not fail the getter that reads it.
            return null;
        }
    }
}
