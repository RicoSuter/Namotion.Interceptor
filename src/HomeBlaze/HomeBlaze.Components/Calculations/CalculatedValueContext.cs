using System.Collections.Immutable;
using HomeBlaze.Services;
using HomeBlaze.Services.Display;
using Namotion.Interceptor.Expressions;

namespace HomeBlaze.Components.Calculations;

/// <summary>
/// Evaluates the expression of a <see cref="CalculatedValue"/>, whose paths resolve from the page that holds it. Created on the
/// stack for one evaluation.
/// </summary>
internal readonly struct CalculatedValueContext(
    SubjectPathResolver resolver,
    CalculatedValue scope,
    CalculatedValueGraph? graph,
    CalculatedValueEvaluation evaluation) : IExpressionContext
{
    public ExpressionValue ResolvePath(string path)
    {
        evaluation.CurrentPath = path;
        var permissions = scope.GetReadPermissions();
        if (ValueReader.ResolveProperty(resolver, scope, path, permissions) is not { } property)
        {
            return ExpressionValue.Missing;
        }

        try
        {
            // Only a value read here shares the graph. A read by another subject can run in a dependency recording of its own, or in
            // none, so that a reused result would miss its sources, and in a circle it can see a fallback of that subject.
            var value = graph is not null && property is { Subject: CalculatedValue used, Name: nameof(CalculatedValue.Value) }
                ? graph.GetResult(used, evaluation)
                : permissions.GetValue(property);

            // As on every path that shows a value: the text of a value that holds a secret member could show the secret.
            return value is not null && SecretValueTypes.HoldsSecret(value) ? ExpressionValue.Missing : ExpressionValue.FromProperty(property, value);
        }
        catch
        {
            // A getter that throws must not fail the value, which is read while its subject attaches.
            return ExpressionValue.Missing;
        }
    }

    // Parsing refuses variables and pipes, so none reaches the context.
    public ExpressionValue ResolveVariable(string variable, string? memberPath) => ExpressionValue.Missing;

    public ExpressionValue ApplyPipe(string name, ImmutableArray<string> arguments, ExpressionValue input) => input;

    public string ToText(ExpressionValue result) => ExpressionDisplay.ToText(result, timeZone: null);
}
