using HomeBlaze.Components.Dialogs;
using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Services.Components;
using MudBlazor;

namespace HomeBlaze.Energy.Blazor.Editing;

/// <summary>Opens the settings of an energy manager from its page and its widget.</summary>
internal static class EnergyManagerSettings
{
    /// <param name="dialogService">The dialog service.</param>
    /// <param name="componentRegistry">The registry that finds the settings.</param>
    /// <param name="manager">The energy manager.</param>
    /// <param name="section">The section to open, or null for the first one that needs something.</param>
    public static Task ShowAsync(
        IDialogService dialogService, SubjectComponentRegistry componentRegistry, EnergyManager manager, EditSection? section = null) =>
        SubjectEditDialog.ShowAsync(
            dialogService,
            componentRegistry,
            manager,
            $"Edit {manager.GetTitle()}",
            new Dictionary<string, object?> { [nameof(EnergyManagerEditComponent.InitialSection)] = section });
}
