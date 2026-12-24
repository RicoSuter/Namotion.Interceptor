using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Editing.Validation;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Services;

namespace HomeBlaze.Energy.Blazor.Status;

/// <summary>
/// What the status of an energy manager means for its owner, in the words of the settings.
/// </summary>
/// <param name="Text">What it means and what to do.</param>
/// <param name="Details">What the energy manager reports, with names and addresses from the file, or null when it says no more than the text.</param>
/// <param name="Section">The section of the settings that it is about, or null.</param>
/// <param name="IsWaiting">Whether it can end by itself within some minutes.</param>
internal sealed record StatusNotice(string Text, string? Details, EditSection? Section, bool IsWaiting)
{
    // An address is always in these.
    private const string AddressStart = "('/";

    /// <summary>Creates the notice for the present status, or null when there is nothing to say.</summary>
    public static StatusNotice? Create(EnergyManager manager, SubjectPathResolver resolver, TimeProvider timeProvider)
    {
        var message = manager.StatusMessage;
        if (manager.Status is ServiceStatus.Error or ServiceStatus.Starting)
        {
            return DescribeSettings(manager, resolver, timeProvider) ?? DescribeOther(manager.Status, message);
        }

        return string.IsNullOrEmpty(message) ? null : DescribeMessage(message);
    }

    private static StatusNotice? DescribeSettings(EnergyManager manager, SubjectPathResolver resolver, TimeProvider timeProvider)
    {
        var (message, isWaiting) = (manager.StatusMessage, manager.Status == ServiceStatus.Starting);
        if (!isWaiting && new EnergyConfigurationEditor(manager, resolver, timeProvider).GetIgnoredSettings().Count > 0)
        {
            return new StatusNotice("The file of this energy manager has settings that cannot be used.", message, Section: null, isWaiting);
        }

        var (draft, values) = (EnergyManagerDraft.From(manager), new DeviceValues(manager, resolver, timeProvider));
        var problems = isWaiting ? [] : DraftValidator.Validate(draft, values, DateOnly.FromDateTime(timeProvider.GetLocalNow().DateTime));
        if (problems.Count > 0)
        {
            var first = problems.FirstOrDefault(problem => !problem.IsMissing) ?? problems[0];
            var others = problems.Count > 1 ? $" The settings show {problems.Count - 1} more." : null;
            var text = first.IsMissing ? $"\"{first.Label}\" is still needed in the settings." : $"Please correct \"{first.Label}\". {first.Text}";
            return new StatusNotice($"{text}{others}", message, first.Section, isWaiting);
        }

        var missing = DraftValidator.FindUnresolved(draft, values);
        return missing.Count > 0 ? new StatusNotice(DescribeMissing([.. missing.Select(entry => entry.Label)], isWaiting), message, missing[0].Section, isWaiting) : null;
    }

    private static string DescribeMissing(string[] labels, bool isWaiting)
    {
        var quoted = labels.Select(label => $"\"{label}\"").ToArray();
        if (quoted.Length == 1)
        {
            return isWaiting
                ? $"Waiting for {quoted[0]}. HomeBlaze may still be loading it."
                : $"{quoted[0]} was not found. It may have been renamed or removed. Choose it again in the settings.";
        }

        var names = $"{string.Join(", ", quoted[..^1])} and {quoted[^1]}";
        return isWaiting
            ? $"Waiting for {names}. HomeBlaze may still be loading them."
            : $"{names} were not found. They may have been renamed or removed. Choose them again in the settings.";
    }

    // A message while waiting has no more to say than that.
    private static StatusNotice DescribeOther(ServiceStatus status, string? message) => status == ServiceStatus.Starting
        ? new StatusNotice("Waiting for recorded values.", Details: null, Section: null, IsWaiting: true)
        : new StatusNotice("The results could not be calculated. HomeBlaze tries it again every minute.", message, Section: null, IsWaiting: false);

    // The list of addresses stands behind what is the same for an owner whatever is missing.
    private static StatusNotice DescribeMessage(string message)
    {
        if (!message.Contains(AddressStart, StringComparison.Ordinal))
        {
            return new StatusNotice(message, Details: null, Section: null, IsWaiting: false);
        }

        var end = message.IndexOfAny(['.', ':']);
        return new StatusNotice($"{message[..end]}. Check whether your devices were offline.", message, Section: null, IsWaiting: false);
    }
}
