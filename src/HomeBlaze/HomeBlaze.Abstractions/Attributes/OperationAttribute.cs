namespace HomeBlaze.Abstractions.Attributes;

/// <summary>
/// Marks a method as an operation that can be invoked from the UI.
/// Operations are methods with side effects (e.g., TurnOn(), Reset()).
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public class OperationAttribute : SubjectMethodAttribute
{
    /// <summary>
    /// If true, shows a confirmation dialog before executing.
    /// Use for dangerous or irreversible operations.
    /// Such operations cannot be invoked through MCP, by agents or external clients. A method that implements an
    /// interface operation or overrides a base class operation that sets this keeps the requirement and is an
    /// operation, whatever its own attribute says.
    /// </summary>
    public bool RequiresConfirmation { get; set; }

    /// <summary>
    /// If true, only a person at a user interface can complete the operation, for example because it opens a dialog.
    /// Such operations cannot be invoked through MCP, by agents or by automations. A method that implements an
    /// interface operation or overrides a base class operation that sets this keeps the requirement and is an
    /// operation, whatever its own attribute says.
    /// </summary>
    public bool RequiresUserInterface { get; set; }

    /// <summary>
    /// What the operation is for; <see cref="OperationPurpose.None"/> by default. Independent of
    /// <see cref="RequiresConfirmation"/>, which still decides whether agents may call the operation. Ignored on an
    /// operation with a parameter that requires input.
    /// </summary>
    public OperationPurpose Purpose { get; set; }
}
