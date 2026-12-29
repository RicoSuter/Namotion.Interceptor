using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Calculations;
using HomeBlaze.Services;
using HomeBlaze.Services.Display;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Expressions;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Components;

/// <summary>
/// Gives a calculation a name, so that the expressions and the widgets of a page use its result as the path <c>name/Value</c>.
/// Shows nothing itself, except for an error in its expression.
/// </summary>
// Not [PageLayout]: it reads its operands without asking who views or wrote the page, so a page edit through the operations
// could otherwise show values that its author may not read.
[Category("Dashboard")]
[Description("A calculation with a name, for the expressions and widgets of a page")]
[DisplayName("Calculated value")]
[SubjectIcon("Calculate")]
[InterceptorSubject]
public partial class CalculatedValue : IConfigurable, ITitleProvider, ICalculatedValue
{
    private readonly SubjectPathResolver _pathResolver;
    private readonly UnattendedReadPermissions _readPermissions;
    private ParsedCalculation? _calculation;

    /// <summary>Creates a calculated value; the services come from dependency injection and include the <see cref="AuthorizationService"/> that <c>AddHomeBlazeAuthorization</c> registers.</summary>
    public CalculatedValue(SubjectPathResolver pathResolver, AuthorizationService authorizationService)
    {
        _pathResolver = pathResolver;
        _readPermissions = UnattendedReadPermissions.For(authorizationService);
    }

    /// <summary>
    /// The calculation in the language of the page expressions, such as <c>(/A/Power ?? 0) + (/B/Power ?? 0)</c>, without
    /// pipes and variables. A relative path and the name of a block resolve from the page that holds the calculated value.
    /// </summary>
    [Configuration]
    public partial string? Expression { get; set; }

    /// <summary>
    /// The unit of the result, which has none of its own. Without it the value is shown without a unit.
    /// </summary>
    [Configuration]
    public partial StateUnit Unit { get; set; }

    /// <summary>
    /// The result, or null while an operand is missing, when <see cref="GetError"/> gives an error, and for a result that is a subject.
    /// </summary>
    // Declared and not a dynamic property: the registry answers a read of a dynamic derived property during its own evaluation
    // itself, so that a circle through another subject could not be told from a missing operand.
    [Derived]
    public object? Value => Calculate(GetCalculation(), out _);

    /// <summary>The metadata of <see cref="Value"/>, which has the configured unit and turns the history off.</summary>
    // The position is the one that [State] gives when none is set, which orders the value after the states that have one.
    [Derived]
    [PropertyAttribute(nameof(Value), KnownAttributes.State)]
    public StateMetadata Value_State => new() { Unit = Unit, IsHistorized = false, Position = int.MaxValue };

    public string? Title => null;

    /// <summary>
    /// Gets what is wrong with the expression, such as <c>Expression: expected ')' at position 5</c>, or null. A value that uses
    /// itself through other calculated values gives an error that names the way, also when a part of it is not evaluated right now.
    /// A way through another subject is an error only while the evaluation takes it.
    /// </summary>
    public string? GetError()
    {
        var calculation = GetCalculation();
        Calculate(calculation, out var error);
        if (error is not null)
        {
            return $"{nameof(Expression)}: {error}";
        }

        return calculation.Expression is null
            ? "Needs an Expression: a calculation such as ../Meter/Power * 2"
            : null;
    }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    /// <summary>Gets the permissions the operands are read with: those of virtual subjects, not of a viewer, as the value is the same for every viewer.</summary>
    internal IUserPermissions GetReadPermissions() => _readPermissions;

    internal ParsedCalculation GetCalculation()
    {
        var text = Expression;
        var calculation = _calculation;
        if (calculation is null || !string.Equals(calculation.Text, text, StringComparison.Ordinal))
        {
            // Replaced as a whole, so that another thread sees the text and its expression together.
            calculation = ParsedCalculation.Parse(text);
            _calculation = calculation;
        }

        return calculation;
    }

    /// <summary>Evaluates a calculation in the place of this value, such as the one that is being edited.</summary>
    internal object? Calculate(ParsedCalculation calculation, out string? error)
    {
        error = calculation.Error;
        if (calculation.Expression is not { } expression)
        {
            return null;
        }

        var graph = calculation.ValuePaths.IsEmpty ? null : new CalculatedValueGraph(this, calculation);
        error = graph?.GetError();
        return error is null ? Evaluate(expression, graph, out _, out error) : null;
    }

    /// <summary>Evaluates an expression as a part of the evaluation that has the graph, null for one that uses no calculated value.</summary>
    internal object? Evaluate(ParsedExpression expression, CalculatedValueGraph? graph, out int rowLength, out string? error)
    {
        var result = CalculatedValueEvaluation.Evaluate(this, expression, graph, _pathResolver, out rowLength, out error);
        return result.Value is IInterceptorSubject ? null : result.Value;
    }

    /// <summary>Gets the calculated value whose <see cref="Value"/> a path of an expression of this value leads to, or null.</summary>
    internal CalculatedValue? FindCalculatedValue(string path) =>
        ValueReader.ResolveProperty(_pathResolver, this, path, GetReadPermissions())?.Subject as CalculatedValue;
}
