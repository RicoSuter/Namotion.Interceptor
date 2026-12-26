using System.Collections.Immutable;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Display;
using Namotion.Interceptor;
using Namotion.Interceptor.Expressions;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>
/// Resolves the paths of a virtual property's expression from the subject the property is on.
/// </summary>
internal readonly struct VirtualExpressionContext(SubjectPathResolver resolver, IInterceptorSubject scope, IUserPermissions permissions) : IExpressionContext
{
    public ExpressionValue ResolvePath(string path)
    {
        if (VirtualExpression.ResolveProperty(resolver, path, scope, permissions) is not { } property)
        {
            return ExpressionValue.Missing;
        }

        // As on every path that shows a value: the text of a value that holds a secret member could show the secret.
        // Through the permissions, as automations read, so that an order of a container names only the children they read.
        var value = permissions.GetValue(property);
        return value is not null && SecretValueTypes.HoldsSecret(value) ? ExpressionValue.Missing : ExpressionValue.FromProperty(property, value);
    }

    public ExpressionValue ResolveVariable(string variable, string? memberPath) => ExpressionValue.Missing;

    // Parsing rejects pipes, so none reaches the context.
    public ExpressionValue ApplyPipe(string name, ImmutableArray<string> arguments, ExpressionValue input) => input;

    public string ToText(ExpressionValue result) => ExpressionDisplay.ToText(result, timeZone: null);
}
