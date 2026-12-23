using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using HomeBlaze.Virtual.Json.Path;
using HomeBlaze.Virtual.Model;

namespace HomeBlaze.Virtual.Json;

/// <summary>Combines the values of a selection into the value of a data type, skipping JSON null.</summary>
internal static class JsonAggregation
{
    public static bool TryAggregate(
        JsonPathSelection selection,
        VirtualAggregate aggregate,
        VirtualDataType dataType,
        out object? value,
        [NotNullWhen(false)] out string? error)
    {
        return aggregate switch
        {
            VirtualAggregate.Count => JsonValueConverter.TryConvert(Count(selection), dataType, out value, out error),
            VirtualAggregate.Sum => TrySum(selection, dataType, out value, out error),
            VirtualAggregate.Minimum => TryTakeMinimumOrMaximum(selection, takeLargest: false, dataType, out value, out error),
            VirtualAggregate.Maximum => TryTakeMinimumOrMaximum(selection, takeLargest: true, dataType, out value, out error),
            VirtualAggregate.First => TryTakeFirst(selection, dataType, out value, out error),
            _ => throw new ArgumentOutOfRangeException(nameof(aggregate), aggregate, null)
        };
    }

    private static int Count(JsonPathSelection selection)
    {
        var count = 0;
        for (var index = 0; index < selection.Count; index++)
        {
            if (selection[index].ValueKind != JsonValueKind.Null)
            {
                count++;
            }
        }

        return count;
    }

    private static bool TrySum(
        JsonPathSelection selection, VirtualDataType dataType, out object? value, [NotNullWhen(false)] out string? error)
    {
        value = null;

        var sum = 0m;
        for (var index = 0; index < selection.Count; index++)
        {
            var element = selection[index];
            if (element.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (!TryGetNumber(element, out var number, out error))
            {
                return false;
            }

            try
            {
                sum += number;
            }
            catch (OverflowException)
            {
                error = "The sum is too large.";
                return false;
            }
        }

        return JsonValueConverter.TryConvert(sum, dataType, out value, out error);
    }

    // The selected element is converted rather than its number, so that it follows the same rules as a single value.
    private static bool TryTakeMinimumOrMaximum(
        JsonPathSelection selection, bool takeLargest, VirtualDataType dataType, out object? value, [NotNullWhen(false)] out string? error)
    {
        value = null;

        JsonElement selected = default;
        var selectedNumber = 0m;
        for (var index = 0; index < selection.Count; index++)
        {
            var element = selection[index];
            if (element.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (!TryGetNumber(element, out var number, out error))
            {
                return false;
            }

            if (selected.ValueKind == JsonValueKind.Undefined || (takeLargest ? number > selectedNumber : number < selectedNumber))
            {
                selected = element;
                selectedNumber = number;
            }
        }

        // Without a number the element is still undefined, which converts to no value.
        return JsonValueConverter.TryConvert(selected, dataType, out value, out error);
    }

    private static bool TryTakeFirst(
        JsonPathSelection selection, VirtualDataType dataType, out object? value, [NotNullWhen(false)] out string? error)
    {
        for (var index = 0; index < selection.Count; index++)
        {
            if (selection[index].ValueKind != JsonValueKind.Null)
            {
                return JsonValueConverter.TryConvert(selection[index], dataType, out value, out error);
            }
        }

        value = null;
        error = null;
        return true;
    }

    private static bool TryGetNumber(JsonElement element, out decimal number, [NotNullWhen(false)] out string? error)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return JsonValueConverter.TryGetNumber(element, out number, out error);
        }

        number = 0m;
        error = $"The query finds {JsonValueConverter.DescribeKind(element)}, and only numbers can be aggregated.";
        return false;
    }
}
