using HomeBlaze.Automation.Expressions;

namespace HomeBlaze.Automation.Runtime;

/// <summary>
/// Where an action runs: its rule, the evaluation of its arguments, whether an event is captured, and the roles that decide
/// what it may call and write.
/// </summary>
internal sealed record ActionScope(
    AutomationRule Rule,
    AutomationEvaluation Evaluation,
    bool AllowsEvent,
    IReadOnlyList<string> Roles);
