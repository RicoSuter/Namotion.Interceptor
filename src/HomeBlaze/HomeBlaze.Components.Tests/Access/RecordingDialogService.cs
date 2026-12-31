using System.Reflection;
using MudBlazor;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>
/// An <see cref="IDialogService"/> that counts the dialogs shown and renders none, as if each was canceled; create it with
/// <see cref="Create"/>. Linked into the test projects that check who may open a dialog.
/// </summary>
public class RecordingDialogService : DispatchProxy
{
    /// <summary>Gets the number of calls of a method of the service whose name starts with <c>Show</c>.</summary>
    public int ShowCount { get; private set; }

    /// <summary>Creates the service and the recorder that counts its calls.</summary>
    public static (IDialogService Service, RecordingDialogService Recorder) Create()
    {
        var service = Create<IDialogService, RecordingDialogService>();
        return (service, (RecordingDialogService)(object)service);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var returnType = targetMethod!.ReturnType;
        if (targetMethod.Name.StartsWith("Show", StringComparison.Ordinal))
        {
            ShowCount++;
        }

        if (returnType == typeof(Task<IDialogReference>))
        {
            var reference = new DialogReference(Guid.NewGuid(), (IDialogService)(object)this);
            reference.Dismiss(DialogResult.Cancel());
            return Task.FromResult<IDialogReference>(reference);
        }

        if (returnType == typeof(Task))
        {
            return Task.CompletedTask;
        }

        if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
        {
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(returnType.GetGenericArguments()[0]).Invoke(null, [null]);
        }

        return returnType.IsValueType && returnType != typeof(void) ? Activator.CreateInstance(returnType) : null;
    }
}
