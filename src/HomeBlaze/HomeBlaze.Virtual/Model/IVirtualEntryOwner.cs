using HomeBlaze.Virtual.Validation;
using Namotion.Interceptor;

namespace HomeBlaze.Virtual.Model;

/// <summary>A subject whose entries become properties when it attaches, and that takes part in the cycle check of the others.</summary>
public interface IVirtualEntryOwner : IInterceptorSubject
{
    /// <summary>Gets the configured entries of the subject with the rules of its type.</summary>
    VirtualEntries GetEntries();
}
