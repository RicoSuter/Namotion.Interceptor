namespace HomeBlaze.Components.Abstractions;

/// <summary>
/// Thrown by <see cref="ISubjectEditComponent.SaveAsync"/> when the save failed and the component has already told the user
/// why, such as through the refusal or error dialog of the operation that saves. The host keeps the editor open and does not
/// report the failure again.
/// </summary>
public sealed class ReportedSaveFailureException : Exception
{
    /// <summary>Initializes a new instance with the message and the exception that made the save fail, if any.</summary>
    public ReportedSaveFailureException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
