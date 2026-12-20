using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Validation;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>A subject that applies its entries with the rules of an HTTP subject, without reading anything.</summary>
[InterceptorSubject]
internal partial class JsonEntryTestSubject : IVirtualEntryOwner, ILifecycleHandler
{
    private readonly VirtualEntryHost _host;
    private readonly VirtualEntries _entries;

    public JsonEntryTestSubject(IReadOnlyDictionary<string, VirtualProperty> properties, VirtualRuntime runtime, VirtualEntryRules rules)
    {
        _entries = new VirtualEntries(properties, rules);
        _host = new VirtualEntryHost(this, runtime);
    }

    public VirtualEntries GetEntries() => _entries;

    void ILifecycleHandler.HandleLifecycleChange(SubjectLifecycleChange change)
    {
        if (!ReferenceEquals(change.Subject, this))
        {
            return;
        }

        if (change.IsContextAttach)
        {
            _host.Attach();
        }
        else if (change.IsContextDetach)
        {
            _host.Detach();
        }
    }
}
