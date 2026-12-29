using HomeBlaze.Virtual.Validation;
using Namotion.Interceptor;

namespace HomeBlaze.Virtual.Model;

/// <summary>A subject whose configured entries become its properties when it attaches.</summary>
internal interface IVirtualEntryOwner : IInterceptorSubject
{
    /// <summary>Gets the configured entries of the subject with the rules of its type.</summary>
    VirtualEntries GetEntries();
}
