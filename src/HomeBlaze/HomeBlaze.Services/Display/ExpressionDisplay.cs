using System.Collections.Immutable;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Components.Abstractions.Expressions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Expressions;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Services.Display;

/// <summary>Where an expression stands, which decides the pipes and variables it may use.</summary>
public enum ExpressionUse
{
    /// <summary>The text of a page: the pipes <c>display</c>, <c>raw</c>, <c>unit</c> and <c>map</c>, and no variable.</summary>
    PageText,

    /// <summary>
    /// The text of a case of a value map: the pipes <c>display</c>, <c>raw</c> and <c>unit</c>, and the variables. It may
    /// not use <c>map</c>, so that a map cannot reach itself through the text of its cases.
    /// </summary>
    CaseText,

    /// <summary>The condition of a case of a value map: no pipe, and the variables.</summary>
    CaseCondition,

    /// <summary>
    /// A text argument of a widget that binds <c>value</c> and <c>subject</c> from its <c>Path</c>, such as the label of a
    /// value tile: the pipes <c>display</c>, <c>raw</c>, <c>unit</c> and <c>map</c>, and the variables.
    /// </summary>
    WidgetText,

    /// <summary>
    /// A text argument of a widget without a <c>Path</c>, such as the title of a card: the pipes <c>display</c>,
    /// <c>raw</c>, <c>unit</c> and <c>map</c>, and no variable.
    /// </summary>
    WidgetTextWithoutPath,

    /// <summary>The expression of a calculated value: no pipe, and no variable.</summary>
    CalculatedValue
}

/// <summary>
/// How the expressions of pages write their results, and which pipes and variables an expression may use where it stands.
/// </summary>
public static class ExpressionDisplay
{
    /// <summary>The character between the segments of the paths in the expressions of pages.</summary>
    public const char PathSeparator = '/';

    /// <summary>The pipe that formats a value as the property panel shows it. It is the default.</summary>
    internal const string DisplayPipe = "display";

    /// <summary>The pipe that writes a value the same way on every system.</summary>
    internal const string RawPipe = "raw";

    /// <summary>The pipe that applies a value map to the value, <c>map:name</c>.</summary>
    public const string MapPipe = "map";

    /// <summary>The pipe that shows a number as a property with a unit is shown, <c>unit:name</c>.</summary>
    internal const string UnitPipe = "unit";

    /// <summary>
    /// Gets the text that shows a result: the text of a pipe as it is, otherwise the value formatted for display with the
    /// unit of its property, and an empty text for a missing value.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="timeZone">The time zone of the viewer for dates, or null for that of the server.</param>
    public static string ToText(ExpressionValue result, ITimeZoneDisplay? timeZone)
    {
        if (result.IsText)
        {
            return (string)result.Value!;
        }

        if (result.Value is not { } value)
        {
            return string.Empty;
        }

        return result.Property is { } property
            ? property.GetPropertyDisplayValue(value, timeZone)
            : StateUnitExtensions.FormatDisplayValue(value, timeZone);
    }

    /// <summary>
    /// Evaluates an expression for the preview of an expression field. <see cref="ExpressionPreview.Result"/> is true or
    /// false for a boolean and null for anything else or a missing value. A value that throws when it is read or shown is
    /// missing, and the text says why.
    /// </summary>
    /// <param name="evaluate">Evaluates the expression with the current values.</param>
    /// <param name="timeZone">The time zone of the viewer for dates, or null for that of the server.</param>
    public static ExpressionPreview ToPreview(Func<ExpressionValue> evaluate, ITimeZoneDisplay? timeZone)
    {
        try
        {
            var value = evaluate();
            return value.IsMissing
                ? new ExpressionPreview(null, null, null)
                : new ExpressionPreview(value.Value as bool?, value.Value, ToText(value, timeZone));
        }
        catch (Exception exception)
        {
            return new ExpressionPreview(null, null, ToUnreadableText(exception));
        }
    }

    /// <summary>Gets the text a preview shows in place of a value that threw when it was read or shown.</summary>
    public static string ToUnreadableText(Exception exception) => $"cannot be read: {exception.Message}";

    /// <summary>Applies the pipe <c>display</c> or <c>raw</c>, which <see cref="Check"/> accepted.</summary>
    internal static ExpressionValue ApplyFormat(string name, ExpressionValue input, ITimeZoneDisplay? timeZone) =>
        ExpressionValue.FromText(name.Equals(RawPipe, StringComparison.OrdinalIgnoreCase)
            ? input.IsText ? (string)input.Value! : RawValueFormatter.Format(input.Value)
            : ToText(input, timeZone));

    /// <summary>
    /// Shows a number as a property with the unit is shown, and a missing value as an empty text. The unit says what the
    /// number is and converts nothing, so a value of a property that has another unit gives a message, and so does a value
    /// that is no number.
    /// </summary>
    /// <param name="unitName">The name of the unit, which <see cref="Check"/> accepted.</param>
    /// <param name="input">The value.</param>
    internal static ExpressionValue ApplyUnit(string unitName, ExpressionValue input)
    {
        if (input.Value is not { } value)
        {
            return ExpressionValue.FromText(string.Empty);
        }

        TryGetUnit(unitName, out var unit);
        if (input.Property?.TryGetStateMetadata()?.Unit is { } propertyUnit and not StateUnit.Default && propertyUnit != unit)
        {
            return ExpressionValue.FromText($"The value already has the unit {propertyUnit}");
        }

        return ExpressionValue.FromText(ParameterConverter.IsNumber(value.GetType())
            ? StateUnitExtensions.FormatDisplayValue(value, unit)
            : "The pipe 'unit' needs a number");
    }

    /// <summary>
    /// Applies a pipe that <see cref="Check"/> or <see cref="CheckFormatPipe"/> accepted: <c>map</c> with the map that
    /// <paramref name="scope"/> names, <c>unit</c>, <c>display</c> or <c>raw</c>.
    /// </summary>
    /// <param name="name">The name of the pipe.</param>
    /// <param name="arguments">The arguments of the pipe; <c>map</c> has the name of the map as its one argument, and <c>unit</c> that of the unit.</param>
    /// <param name="input">The value the pipe applies to.</param>
    /// <param name="resolver">The resolver of the name of a map.</param>
    /// <param name="scope">The subject the name of a map resolves from, such as the page or the widget.</param>
    /// <param name="timeZone">The time zone of the viewer for dates, or null for that of the server.</param>
    /// <param name="permissions">The permissions of the viewer, for whom a property of a case of the map that it may not read is missing.</param>
    public static ExpressionValue ApplyPipe(
        string name,
        ImmutableArray<string> arguments,
        ExpressionValue input,
        SubjectPathResolver resolver,
        IInterceptorSubject scope,
        ITimeZoneDisplay? timeZone,
        IUserPermissions permissions)
    {
        if (name.Equals(MapPipe, StringComparison.OrdinalIgnoreCase))
        {
            return ApplyMap(resolver, scope, arguments[0], input, timeZone, permissions);
        }

        return name.Equals(UnitPipe, StringComparison.OrdinalIgnoreCase)
            ? ApplyUnit(arguments[0], input)
            : ApplyFormat(name, input, timeZone);
    }

    /// <summary>
    /// Applies a value map to a value: the text of the first case that matches, otherwise the text of the value. A name
    /// that leads to no map, through a member <paramref name="permissions"/> do not allow to read, or to a map they do not
    /// show or none of whose members they allow to read, gives <c>Cannot resolve map: name</c>, and a map with a mistake
    /// gives its message.
    /// </summary>
    /// <param name="resolver">The resolver of the name of the map and of the paths of its cases.</param>
    /// <param name="scope">The subject the name resolves from, such as the page or the widget, like the <c>Map</c> of a widget.</param>
    /// <param name="mapName">The name or path of the map.</param>
    /// <param name="input">The value, bound as <see cref="ValueBinding.FromExpressionValue"/> binds it.</param>
    /// <param name="timeZone">The time zone of the viewer for dates, or null for that of the server.</param>
    /// <param name="permissions">The permissions of the viewer, for whom a property of a case that it may not read is missing.</param>
    internal static ExpressionValue ApplyMap(
        SubjectPathResolver resolver,
        IInterceptorSubject scope,
        string mapName,
        ExpressionValue input,
        ITimeZoneDisplay? timeZone,
        IUserPermissions permissions)
    {
        if (ResolveReadableMap(resolver, scope, mapName, permissions) is not IValueMap valueMap)
        {
            return ExpressionValue.FromText($"Cannot resolve map: {mapName}");
        }

        if (valueMap.GetError() is { } error)
        {
            return ExpressionValue.FromText(error);
        }

        var binding = ValueBinding.FromExpressionValue(input);
        return ExpressionValue.FromText(valueMap.GetText(binding, resolver, timeZone, permissions) ?? ToText(input, timeZone));
    }

    /// <summary>
    /// Resolves the name or path of a value map for a viewer, as the pipe <c>map</c> and the <c>Map</c> of a widget do: the
    /// subject that <paramref name="mapName"/> leads to from <paramref name="scope"/>, when the viewer may read every member
    /// the path reads through, is shown the subject and may read one of its members; otherwise null, as for a name that
    /// leads nowhere, also for a malformed name.
    /// </summary>
    /// <param name="resolver">The resolver of the name.</param>
    /// <param name="scope">The subject the name resolves from, such as the page or the widget.</param>
    /// <param name="mapName">The name or path of the map.</param>
    /// <param name="permissions">The permissions of the viewer.</param>
    public static IInterceptorSubject? ResolveReadableMap(
        SubjectPathResolver resolver, IInterceptorSubject scope, string mapName, IUserPermissions permissions)
    {
        IInterceptorSubject? map;
        try
        {
            map = resolver.ResolveScopedSubject(mapName, PathStyle.Canonical, scope, permissions);
        }
        catch
        {
            // The name is written by the author of a page, and a malformed one must not take the page down.
            map = null;
        }

        return map is not null && IsReadable(map, permissions) ? map : null;
    }

    // A map that the caller may not reach reads as a missing one, so that neither its texts nor its existence are shown.
    // It is reachable when a member of it may be read.
    private static bool IsReadable(IInterceptorSubject map, IUserPermissions permissions)
    {
        if (map.TryGetRegisteredSubject() is not { } registered)
        {
            return true;
        }

        foreach (var property in registered.Properties)
        {
            if (!property.IsAttribute && permissions.CanRead(property))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets what is wrong with the pipes and variables of an expression where it stands, or null.</summary>
    public static string? Check(ParsedExpression expression, ExpressionUse use)
    {
        if (use == ExpressionUse.CaseCondition && expression.Pipes.Length > 0)
        {
            return "A condition takes no pipes";
        }

        if (use == ExpressionUse.CalculatedValue && expression.Pipes.Length > 0)
        {
            return "A calculated value takes no pipes";
        }

        for (var index = 0; index < expression.Pipes.Length; index++)
        {
            var pipe = expression.Pipes[index];
            if (pipe.Name.Equals(MapPipe, StringComparison.OrdinalIgnoreCase))
            {
                if (use == ExpressionUse.CaseText)
                {
                    return "The pipe 'map' cannot be used in the text of a case";
                }

                if (index > 0)
                {
                    return "The pipe 'map' must be the first pipe";
                }

                if (pipe.Arguments.Length != 1)
                {
                    return "The pipe 'map' takes the name of a value map, such as map:wallbox";
                }

                continue;
            }

            if (CheckFormatPipe(pipe, index) is { } pipeError)
            {
                return pipeError;
            }
        }

        var placeWithoutVariables = use switch
        {
            ExpressionUse.PageText => "the text of a page",
            ExpressionUse.WidgetTextWithoutPath => "a widget without a Path",
            ExpressionUse.CalculatedValue => "a calculated value",
            _ => null
        };

        foreach (var path in expression.Paths)
        {
            if (!ExpressionVariables.TryGetVariable(path, PathSeparator, out var variable, out var memberPath))
            {
                continue;
            }

            if (placeWithoutVariables is not null)
            {
                return $"'{variable}' is not available in {placeWithoutVariables}";
            }

            if (GetVariablePathError(variable, memberPath) is { } pathError)
            {
                return pathError;
            }
        }

        return null;
    }

    /// <summary>
    /// Gets what is wrong with a pipe where only the pipes that format a value are available, which are <c>display</c>,
    /// <c>raw</c> and <c>unit</c>, or null.
    /// </summary>
    /// <param name="pipe">The pipe.</param>
    /// <param name="index">The index of the pipe in <see cref="ParsedExpression.Pipes"/>.</param>
    public static string? CheckFormatPipe(ExpressionPipe pipe, int index)
    {
        if (pipe.Name.Equals(UnitPipe, StringComparison.OrdinalIgnoreCase))
        {
            return CheckUnitPipe(pipe, index);
        }

        if (!pipe.Name.Equals(DisplayPipe, StringComparison.OrdinalIgnoreCase) &&
            !pipe.Name.Equals(RawPipe, StringComparison.OrdinalIgnoreCase))
        {
            return $"Unknown pipe '{pipe.Name}'";
        }

        return pipe.Arguments.Length > 0 ? $"The pipe '{pipe.Name}' takes no arguments" : null;
    }

    private static string? CheckUnitPipe(ExpressionPipe pipe, int index)
    {
        if (index > 0)
        {
            return "The pipe 'unit' must be the first pipe";
        }

        if (pipe.Arguments.Length != 1)
        {
            return "The pipe 'unit' takes the name of a unit, such as unit:Watt";
        }

        var name = pipe.Arguments[0];
        if (!TryGetUnit(name, out var unit) || unit == StateUnit.Default)
        {
            return $"Unknown unit '{name}': write {FindUnitWithSymbol(name)?.ToString() ?? "the name of a unit, such as Watt"}";
        }

        return unit == StateUnit.HexColor ? $"'{name}' is not a unit of a number" : null;
    }

    // Compares the symbol exactly, since case tells units apart, as in "mA" and "MA".
    private static StateUnit? FindUnitWithSymbol(string symbol)
    {
        foreach (var unit in Enum.GetValues<StateUnit>())
        {
            if (unit != StateUnit.HexColor && StateUnitExtensions.GetUnitSuffix(unit) == symbol)
            {
                return unit;
            }
        }

        return null;
    }

    // Enum.TryParse also reads a number and a list of names, such as "3" and "Watt, Volt".
    private static bool TryGetUnit(string name, out StateUnit unit) =>
        Enum.TryParse(name, ignoreCase: true, out unit) &&
        name.Equals(Enum.GetName(unit), StringComparison.OrdinalIgnoreCase);

    private static string? GetVariablePathError(string variable, string? memberPath)
    {
        if (memberPath is null)
        {
            return null;
        }

        if (variable == ExpressionVariables.Value)
        {
            return "'value' has no members: write subject/... to read a property of its subject";
        }

        if (memberPath.Length == 0)
        {
            return "expected a name after 'subject/'";
        }

        if (memberPath[0] == PathSeparator)
        {
            return "a path starts at the subject and cannot start with '/'";
        }

        return null;
    }
}
