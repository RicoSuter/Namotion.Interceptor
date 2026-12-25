using System.Collections.Immutable;
using HomeBlaze.Components.Abstractions.Expressions;
using Namotion.Interceptor.Expressions;

namespace HomeBlaze.Services;

/// <summary>
/// Writes and reads durations as automation expressions do, such as <c>20s</c>, <c>10m</c> or <c>1h30m</c>: the units
/// <c>d</c>, <c>h</c>, <c>m</c>, <c>s</c> and <c>ms</c> from the largest to the smallest. Automations and the operation
/// dialog read durations with it; <see cref="DurationFormat"/> writes them.
/// </summary>
public static class AutomationDuration
{
    /// <summary>
    /// The longest duration an automation takes, 36500 days (about 100 years), so that a hold or a cooldown added to the
    /// current time stays within the range of <see cref="DateTimeOffset"/>.
    /// </summary>
    public static TimeSpan Maximum { get; } = TimeSpan.FromDays(36500);

    /// <inheritdoc cref="DurationFormat.Format"/>
    public static string Format(TimeSpan duration) => DurationFormat.Format(duration);

    /// <summary>
    /// Reads a duration literal such as <c>20s</c> or <c>1h30m</c>, also a sum of such literals; white space around it is
    /// ignored. A text without a unit, a path or a variable is no duration, and neither is a duration longer than
    /// <see cref="Maximum"/> in either direction; the duration is then zero.
    /// </summary>
    public static bool TryParse(string? text, out TimeSpan duration)
    {
        if (TryParseUnlimited(text, out duration) && IsWithinMaximum(duration))
        {
            return true;
        }

        duration = TimeSpan.Zero;
        return false;
    }

    /// <summary>Whether the duration is at most <see cref="Maximum"/> in either direction.</summary>
    public static bool IsWithinMaximum(TimeSpan duration) => duration <= Maximum && duration >= -Maximum;

    /// <summary>Reads a duration literal as <see cref="TryParse"/> does, without the limit of <see cref="Maximum"/>.</summary>
    public static bool TryParseUnlimited(string? text, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text) ||
            !ParsedExpression.TryParse(text.Trim(), SubjectPathResolver.Separator, out var expression, out _) ||
            expression.Paths.Length > 0 ||
            expression.Pipes.Length > 0)
        {
            return false;
        }

        var context = new LiteralContext();
        if (expression.Evaluate(ref context).Value is not TimeSpan value)
        {
            return false;
        }

        duration = value;
        return true;
    }

    // Literals need no context; a path never reaches it, because TryParse refuses expressions with paths.
    private readonly struct LiteralContext : IExpressionContext
    {
        public ExpressionValue ResolvePath(string path) => ExpressionValue.Missing;

        public ExpressionValue ResolveVariable(string variable, string? memberPath) => ExpressionValue.Missing;

        public ExpressionValue ApplyPipe(string name, ImmutableArray<string> arguments, ExpressionValue input) => input;

        public string ToText(ExpressionValue result) => string.Empty;
    }
}
