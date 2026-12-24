using System.Text.Json;
using System.Text.Json.Nodes;
using HomeBlaze.Energy.Blazor.Editing.Devices;
using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;
using HomeBlaze.Energy.Blazor.Editing.Notices;
using HomeBlaze.Energy.Blazor.Editing.Validation;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Services;

namespace HomeBlaze.Energy.Blazor.Editing;

/// <summary>
/// What the parts of the dialog share: the draft and its problems. The dialog cascades it and renders again after every change.
/// </summary>
public sealed class EnergyEditorState
{
    private readonly EnergyConfigurationEditor _editor;
    private readonly ConfigurableSubjectSerializer _serializer;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<(DraftItem Item, string Setting), DraftProblem> _unreadableInputs = [];
    private readonly DeviceSuggestions? _suggestions;
    private string _knownSettings;
    private Task _inputCheck = Task.CompletedTask;
    private string? _fieldToFocus;
    private Func<Task>? _closeOpenList;

    internal EnergyEditorState(EnergyManager manager, SubjectPathResolver resolver, TimeProvider timeProvider, ConfigurableSubjectSerializer serializer)
    {
        Manager = manager;
        _serializer = serializer;
        _timeProvider = timeProvider;
        Values = new DeviceValues(manager, resolver, timeProvider);
        Draft = EnergyManagerDraft.From(manager);
        _editor = new EnergyConfigurationEditor(manager, resolver, timeProvider);
        IgnoredSettings = _editor.GetIgnoredSettings();
        _knownSettings = DescribeSettings();

        // A file with misspelled settings is not a reason to start from nothing.
        IsNew = DeviceSuggestions.IsEmpty(manager) && IgnoredSettings.Count == 0;
        if (IsNew)
        {
            _suggestions = new DeviceSuggestions(Values);
            _suggestions.Apply(Draft);
        }

        Validate();

        // Only now. A part that gets a problem during an edit would open above the field that is edited and push it away.
        if (Draft.Tariff.Periods.Count > 0)
        {
            foreach (var prices in AllPrices)
            {
                prices.IsOpen = FindProblem(prices) is not null;
            }
        }
    }

    /// <summary>Raised with true after every edit of the draft, and with false when a field has a text that is no value, or no longer has one.</summary>
    internal event Action<bool>? Changed;

    internal EnergyManager Manager { get; }

    internal EnergyManagerDraft Draft { get; }

    internal DeviceValues Values { get; }

    private IEnumerable<PricesDraft> AllPrices => Draft.Tariff.Periods.Append<PricesDraft>(Draft.Tariff);

    /// <summary>Whether the energy manager had no settings yet.</summary>
    internal bool IsNew { get; }

    /// <summary>What the configuration file has without an effect. Saving loses it.</summary>
    internal IReadOnlyList<string> IgnoredSettings { get; private set; }

    /// <summary>Everything that keeps the draft from being saved.</summary>
    internal IReadOnlyList<DraftProblem> Problems { get; private set; } = [];

    /// <summary>Why the energy manager rejects a draft in which no field has a problem, in its own words, or null.</summary>
    internal string? Rejection { get; private set; }

    /// <summary>Changes with every change of the draft and its problems.</summary>
    internal int Revision { get; private set; }

    internal bool IsValid => Problems.Count == 0 && Rejection is null;

    /// <summary>
    /// Whether the settings of the energy manager are others than when the dialog was opened. Saving would overwrite them.
    /// </summary>
    internal bool IsChangedElsewhere => DescribeSettings() != _knownSettings;

    /// <summary>Asks the browser whether a date or a time has only some of its parts. Takes the id of the field.</summary>
    internal Func<string, Task<bool>> IsInputIncompleteAsync { get; set; } = _ => Task.FromResult(false);

    /// <summary>Finds the first problem of a field, or null.</summary>
    internal DraftProblem? FindProblem(DraftItem item, string setting) =>
        Problems.FirstOrDefault(problem => problem.Item == item && problem.Setting == setting);

    /// <summary>Finds a problem of a part of the year, a mistake before something that is missing, or null.</summary>
    internal DraftProblem? FindProblem(PricesDraft prices) => Problems.Where(problem => IsIn(problem, prices)).OrderBy(problem => problem.IsMissing).FirstOrDefault();

    /// <summary>Whether a problem belongs to a part of the year. The currency belongs to the tariff, but not to the rest of the year.</summary>
    internal static bool IsIn(DraftProblem problem, PricesDraft prices) =>
        (problem.Item == prices && problem.Setting != nameof(TariffDraft.Currency)) || prices.Windows.Exists(window => window == problem.Item);

    /// <summary>The id of the element that gets the focus when the owner goes to a problem.</summary>
    internal static string GetFieldId(DraftItem item, string setting) => $"{item.Id}-{setting}";

    /// <summary>Changes the draft.</summary>
    internal void Edit(Action edit)
    {
        edit();
        _suggestions?.UpdateBatteryInclusion(Draft.Site);
        Validate();
        Changed?.Invoke(true);
    }

    /// <summary>Sets why the text of a field is no value, or null when it is one. Until then the draft keeps the last value, so it cannot be saved.</summary>
    internal void SetUnreadableInput(DraftItem item, string setting, DraftProblem? problem)
    {
        if (problem is null ? _unreadableInputs.Remove((item, setting)) : !_unreadableInputs.TryGetValue((item, setting), out var previous) || previous != problem)
        {
            if (problem is not null)
            {
                _unreadableInputs[(item, setting)] = problem;
            }

            Validate();
            Changed?.Invoke(false);
        }
    }

    /// <summary>Does something that needs the browser to find out whether a text is a value. Saving waits for it.</summary>
    internal Task CheckInputAsync(Func<Task> check) => _inputCheck = check();

    /// <summary>
    /// Removes an entry of a list. The next one gets the focus or, after the last one, the button that adds one, because the pressed button is gone.
    /// </summary>
    /// <param name="items">The list.</param>
    /// <param name="item">The entry.</param>
    /// <param name="getFieldId">Gets the id of the element of an entry that gets the focus.</param>
    /// <param name="addButtonId">The id of the button that adds an entry.</param>
    internal void Remove<T>(List<T> items, T item, Func<T, string> getFieldId, string addButtonId) => Edit(() =>
    {
        var index = items.IndexOf(item);
        items.RemoveAt(index);
        FocusNext(items, index, getFieldId, addButtonId);
    });

    /// <summary>Lets the entry that is now at the place of a removed one get the focus, or the button that adds one when it was the last.</summary>
    internal void FocusNext<T>(List<T> items, int removedIndex, Func<T, string> getFieldId, string addButtonId) =>
        Focus(removedIndex < items.Count ? getFieldId(items[removedIndex]) : addButtonId);

    /// <summary>Opens what hides the field of a problem and lets the field get the focus.</summary>
    internal void FocusProblem(DraftProblem problem)
    {
        foreach (var prices in AllPrices.Where(prices => IsIn(problem, prices)))
        {
            prices.IsOpen = true;
        }

        Focus(GetFieldId(problem.Item, problem.Setting));
    }

    /// <summary>Lets a field get the focus after the next render.</summary>
    internal void Focus(string fieldId) => _fieldToFocus = fieldId;

    /// <summary>Gets the id of the field that should get the focus now, or null. Each one is returned once.</summary>
    internal string? TakeFieldToFocus()
    {
        var field = _fieldToFocus;
        _fieldToFocus = null;
        return field;
    }

    /// <summary>Lets saving overwrite the settings that were changed elsewhere until now.</summary>
    internal void OverwriteChanges() => _knownSettings = DescribeSettings();

    /// <summary>Sets how to close the list that a field has opened, or null when it is closed.</summary>
    internal void SetOpenList(Func<Task>? close) => _closeOpenList = close;

    /// <summary>Closes the open list, if there is one.</summary>
    internal Task CloseOpenListAsync() => _closeOpenList?.Invoke() ?? Task.CompletedTask;

    /// <summary>Writes the draft to the energy manager.</summary>
    /// <exception cref="InvalidOperationException">
    /// The draft has a problem, which can have appeared only now because a device has changed, or the settings were changed elsewhere and the owner
    /// has not decided yet.
    /// </exception>
    internal async Task SaveAsync()
    {
        await _inputCheck;
        if (IsChangedElsewhere)
        {
            Focus(ChangedSettingsNotice.ElementId);
            throw new InvalidOperationException("The settings were changed elsewhere. Choose at the top which ones you want.");
        }

        Validate();
        if (!IsValid)
        {
            throw new InvalidOperationException(Rejection ?? $"{Problems[0].Label}: {Problems[0].Text}");
        }

        _editor.DiscardIgnoredSettings();
        IgnoredSettings = [];
        Draft.ApplyTo(Manager);
        _knownSettings = DescribeSettings();
    }

    // The car that the owner picks on the page, or that has left, is in the same file but no setting. Saving keeps it.
    private string DescribeSettings()
    {
        var settings = JsonNode.Parse(_serializer.Serialize(Manager))!;
        foreach (var load in settings[JsonNamingPolicy.CamelCase.ConvertName(nameof(Manager.Loads))]?.AsObject() ?? [])
        {
            load.Value?.AsObject().Remove(JsonNamingPolicy.CamelCase.ConvertName(nameof(ChargerLoad.VehicleSelection)));
        }

        return settings.ToJsonString();
    }

    private void Validate()
    {
        Revision++;
        Problems =
        [
            .. _unreadableInputs.Values,
            .. DraftValidator.Validate(Draft, Values, DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime)).Where(problem => !_unreadableInputs.ContainsKey((problem.Item, problem.Setting)))
        ];
        Rejection = Problems.Count == 0 ? _editor.FindError(Draft.ApplyTo) : null;
    }
}
