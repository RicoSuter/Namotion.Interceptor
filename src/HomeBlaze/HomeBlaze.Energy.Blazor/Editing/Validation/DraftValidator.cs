using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>
/// Finds everything that is missing or wrong in a draft, in the order of the dialog. It explains in plain words what the energy manager rejects.
/// </summary>
internal static class DraftValidator
{
    /// <param name="draft">The draft.</param>
    /// <param name="values">Resolves the addresses.</param>
    /// <param name="today">The present day of the installation.</param>
    public static IReadOnlyList<DraftProblem> Validate(EnergyManagerDraft draft, DeviceValues values, DateOnly today)
    {
        var addresses = new AddressValidator(values);
        var waitingTimes = new ProblemList(EditSection.WaitingTimes);
        TimingValidator.Validate(waitingTimes, draft.Timing);
        return
        [
            .. SiteValidator.Validate(draft.Site, addresses),
            .. LoadValidator.Validate(draft, addresses, values),
            .. TariffValidator.Validate(draft.Tariff),
            .. CircuitValidator.Validate(draft),
            .. waitingTimes.Problems,
            .. NotificationValidator.Validate(draft),
            .. GeneralValidator.Validate(draft, today)
        ];
    }

    /// <summary>Finds what the addresses of a draft that lead nowhere are for, in the order of the dialog, with the section that has them.</summary>
    /// <inheritdoc cref="Validate" path="/param"/>
    public static IReadOnlyList<(string Label, EditSection Section)> FindUnresolved(EnergyManagerDraft draft, DeviceValues values)
    {
        var addresses = new AddressValidator(values);
        SiteValidator.Validate(draft.Site, addresses);
        LoadValidator.Validate(draft, addresses, values);
        return addresses.Unresolved;
    }
}
