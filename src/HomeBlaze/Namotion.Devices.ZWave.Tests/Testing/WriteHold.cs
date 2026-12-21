using Namotion.Interceptor;
using Namotion.Interceptor.Interceptors;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>
/// Holds the first write of a property after <see cref="Arm"/> until the test releases it, so that a test can act while
/// the writing thread is inside the code that writes. It holds before the change is published, so the observers of the
/// subject graph keep working meanwhile.
/// </summary>
internal sealed class WriteHold(Func<PropertyReference, bool> predicate) : IWriteInterceptor
{
    private int _isArmed;

    /// <summary>Gets a task that completes when the held write starts.</summary>
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets the gate that releases the held write.</summary>
    public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Holds the next matching write.</summary>
    public void Arm() => Volatile.Write(ref _isArmed, 1);

    /// <inheritdoc />
    public void WriteProperty<TProperty>(ref PropertyWriteContext<TProperty> context, WriteInterceptionDelegate<TProperty> next)
    {
        if (predicate(context.Property) && Interlocked.Exchange(ref _isArmed, 0) == 1)
        {
            Entered.SetResult();
            Release.Task.Wait(TestTimeouts.Default);
        }

        next(ref context);
    }
}
