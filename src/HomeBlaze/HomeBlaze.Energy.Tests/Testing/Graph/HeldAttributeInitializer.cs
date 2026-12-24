using HomeBlaze.Services.Lifecycle;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>
/// Adds the attributes that say what is recorded. It can stop in between, where every device is for a moment while it is added: its properties can
/// already be found, but not yet their attributes.
/// </summary>
internal sealed class HeldAttributeInitializer : IPropertyLifecycleHandler
{
    private readonly PropertyAttributeInitializer _initializer = new();
    private readonly List<SubjectPropertyLifecycleChange> _held = [];

    public bool IsHolding { get; set; }

    public void AttachProperty(SubjectPropertyLifecycleChange change)
    {
        if (IsHolding)
        {
            _held.Add(change);
        }
        else
        {
            _initializer.AttachProperty(change);
        }
    }

    public void DetachProperty(SubjectPropertyLifecycleChange change) => _initializer.DetachProperty(change);

    /// <summary>Adds everything that was held back.</summary>
    public void Release()
    {
        IsHolding = false;
        _held.ForEach(_initializer.AttachProperty);
        _held.Clear();
    }
}
