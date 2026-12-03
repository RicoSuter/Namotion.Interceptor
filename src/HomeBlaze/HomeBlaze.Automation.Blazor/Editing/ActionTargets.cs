using HomeBlaze.Abstractions.Metadata;

namespace HomeBlaze.Automation.Blazor.Editing;

/// <summary>The targets that the action editor offers.</summary>
internal static class ActionTargets
{
    /// <summary>
    /// Gets whether the method is an operation that an automation can call: one that requires neither confirmation by a
    /// person nor a user interface.
    /// </summary>
    public static bool IsCallableOperation(MethodMetadata? method) =>
        method is { Kind: MethodKind.Operation, RequiresConfirmation: false, RequiresUserInterface: false };
}
