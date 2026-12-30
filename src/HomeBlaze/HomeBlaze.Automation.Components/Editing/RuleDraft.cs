using HomeBlaze.Abstractions.Metadata;

namespace HomeBlaze.Automation.Components.Editing;

/// <summary>
/// A rule while it is edited. Its key never changes, so that the history and the checkpoint of a saved rule stay its own.
/// Triggers and actions are immutable values in entries that keep their identity.
/// </summary>
public sealed class RuleDraft
{
    private const string CallPrefix = "call";
    private const string SetPrefix = "set";
    private const string StatePrefix = "state";

    private RuleDraft(string key)
    {
        Key = key;
    }

    internal string Key { get; }

    internal string? Name { get; set; }

    internal AutomationRuleMode Mode { get; set; }

    internal string? InState { get; set; }

    internal string? OnlyIf { get; set; }

    internal List<DraftItem<AutomationTrigger>> Triggers { get; } = [];

    internal List<DraftItem<AutomationAction>> Actions { get; } = [];

    /// <summary>The name, or the key of a rule without a name.</summary>
    internal string DisplayName => string.IsNullOrWhiteSpace(Name) ? Key : Name;

    /// <summary>Whether the rule has an event trigger, so that its arguments may read <c>event</c> and <c>subject</c>.</summary>
    internal bool AllowsEvent => Triggers.Exists(trigger => trigger.Value is SubjectEventTrigger);

    /// <summary>The states the actions of the rule change to.</summary>
    internal IEnumerable<string> TargetStates =>
        Actions.Select(action => action.Value).OfType<ChangeStateAction>().Select(action => action.TargetState);

    /// <summary>The texts the rule evaluates: the expressions of its triggers and Only if, the filters, and the arguments and values of its actions.</summary>
    internal IEnumerable<string> Texts => Triggers.Select(trigger => trigger.Value).SelectMany(GetTexts)
        .Append(OnlyIf)
        .Concat(Actions.Select(action => action.Value).SelectMany(GetTexts))
        .OfType<string>();

    internal static RuleDraft From(string key, AutomationRule rule)
    {
        var draft = new RuleDraft(key) { Name = rule.Name, Mode = rule.Mode, InState = rule.InState, OnlyIf = rule.OnlyIf };
        draft.Triggers.AddRange((rule.Triggers ?? []).OfType<AutomationTrigger>().Select(trigger => new DraftItem<AutomationTrigger>(WithoutNulls(trigger))));
        draft.Actions.AddRange((rule.Actions ?? []).OfType<AutomationAction>().Select(action => new DraftItem<AutomationAction>(WithoutNulls(action))));
        return draft;
    }

    /// <summary>A new rule in dry run with one empty property condition, so that it acts on nothing before it is switched on.</summary>
    internal static RuleDraft Create(string key, string name)
    {
        var draft = new RuleDraft(key) { Name = name, Mode = AutomationRuleMode.DryRun };
        draft.AddTrigger(new PropertyTrigger());
        return draft;
    }

    internal void AddTrigger(AutomationTrigger trigger) => Triggers.Add(new DraftItem<AutomationTrigger>(trigger));

    internal void AddCallOperation() => AddAction(new InvokeOperationAction(), CallPrefix);

    internal void AddSetProperty() => AddAction(new SetPropertyAction(), SetPrefix);

    internal void AddChangeState(string targetState) => AddAction(new ChangeStateAction { TargetState = targetState }, StatePrefix);

    internal void MoveAction(DraftItem<AutomationAction> action, int offset) => DraftLists.Move(Actions, action, offset);

    /// <summary>
    /// The rule as it is saved: a blank name, Only if, rearm or filter is none. An operation action whose operation was changed
    /// keeps only the arguments that its operation, looked up by its path, takes, which the binder requires, and all of them
    /// when the path leads to no operation. Any other action is saved as it was loaded.
    /// </summary>
    internal AutomationRule ToRule(Func<string, MethodMetadata?> getMethod) => new()
    {
        Name = string.IsNullOrWhiteSpace(Name) ? null : Name.Trim(),
        Mode = Mode,
        InState = InState,
        OnlyIf = string.IsNullOrWhiteSpace(OnlyIf) ? null : OnlyIf,
        Triggers = [.. Triggers.Select(trigger => Normalize(trigger.Value))],
        Actions = [.. Actions.Select(action => action.IsOperationChanged ? Prune(action.Value, getMethod) : action.Value)]
    };

    // A configuration file may hold explicit nulls, which the runtime reports as errors and the editor shows as empty
    // inputs. The deserialized arguments are a mutable dictionary that the live action shares, so the draft holds its own copy.
    private static AutomationAction WithoutNulls(AutomationAction action) => (action with { Id = action.Id ?? string.Empty }) switch
    {
        InvokeOperationAction invoke => WithoutNulls(invoke),
        SetPropertyAction set => set with { PropertyPath = set.PropertyPath ?? string.Empty, Value = set.Value ?? string.Empty },
        ChangeStateAction change => change with { TargetState = change.TargetState ?? string.Empty },
        var other => other
    };

    private static InvokeOperationAction WithoutNulls(InvokeOperationAction invoke) => invoke with
    {
        OperationPath = invoke.OperationPath ?? string.Empty,
        Arguments = invoke.Arguments is null ? new Dictionary<string, string>() : new Dictionary<string, string>(invoke.Arguments)
    };

    private static AutomationTrigger WithoutNulls(AutomationTrigger trigger) => trigger switch
    {
        PropertyTrigger property => property with { Expression = property.Expression ?? string.Empty },
        SubjectEventTrigger subjectEvent => subjectEvent with
        {
            SubjectPath = subjectEvent.SubjectPath ?? string.Empty,
            EventType = subjectEvent.EventType ?? string.Empty
        },
        _ => trigger
    };

    private static AutomationAction Prune(AutomationAction action, Func<string, MethodMetadata?> getMethod) =>
        action is InvokeOperationAction invoke
            ? invoke with { Arguments = ArgumentFields.KeepKnown(getMethod(invoke.OperationPath), invoke.Arguments) }
            : action;

    private void AddAction(AutomationAction action, string prefix) =>
        Actions.Add(new DraftItem<AutomationAction>(action with { Id = DraftKeys.NewActionId(prefix, Actions.Select(existing => existing.Value.Id)) }));

    private static IEnumerable<string?> GetTexts(AutomationTrigger trigger) => trigger switch
    {
        PropertyTrigger property => [property.Expression, property.Rearm],
        SubjectEventTrigger subjectEvent => [subjectEvent.Filter],
        _ => []
    };

    private static IEnumerable<string?> GetTexts(AutomationAction action) => action switch
    {
        InvokeOperationAction invoke => invoke.Arguments.Values,
        SetPropertyAction set => [set.Value],
        _ => []
    };

    private static AutomationTrigger Normalize(AutomationTrigger trigger) => trigger switch
    {
        PropertyTrigger { Rearm: { } rearm } property when string.IsNullOrWhiteSpace(rearm) => property with { Rearm = null },
        SubjectEventTrigger { Filter: { } filter } subjectEvent when string.IsNullOrWhiteSpace(filter) => subjectEvent with { Filter = null },
        _ => trigger
    };
}
