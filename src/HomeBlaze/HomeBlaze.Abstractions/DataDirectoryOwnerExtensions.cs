using Namotion.Interceptor;

namespace HomeBlaze.Abstractions;

public static class DataDirectoryOwnerExtensions
{
    /// <summary>
    /// Gets the full path of the owner's data folder from the <see cref="ISubjectDataDirectoryProvider"/> of its
    /// context, or null when the context has none.
    /// </summary>
    /// <exception cref="InvalidOperationException">The owner is not an interceptor subject.</exception>
    public static async Task<string?> GetDataDirectoryAsync(this IDataDirectoryOwner owner, CancellationToken cancellationToken)
    {
        var subject = owner as IInterceptorSubject ?? throw new InvalidOperationException(
            $"The data directory owner '{owner.GetType().FullName}' is not an interceptor subject.");

        var provider = subject.Context.TryGetService<ISubjectDataDirectoryProvider>();
        return provider is null ? null : await provider.GetDataDirectoryAsync(owner, cancellationToken);
    }
}
