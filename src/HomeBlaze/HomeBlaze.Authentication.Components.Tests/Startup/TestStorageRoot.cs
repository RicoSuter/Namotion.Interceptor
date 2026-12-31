using HomeBlaze.Abstractions;
using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Authentication.Components.Tests.Startup;

/// <summary>A root storage that stores nothing; every operation but <see cref="IStorageContainer.Status"/> is not supported.</summary>
public abstract class TestStorageRoot : IStorageContainer, IConfigurable
{
    public abstract StorageStatus Status { get; }

    public IReadOnlyCollection<string> ChildNames => [];

    public Task<BlobMetadata?> GetBlobMetadataAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Stream> ReadBlobAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task WriteBlobAsync(string path, Stream content, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task WriteBlobAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task DeleteBlobAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task AddSubjectAsync(string path, IInterceptorSubject subject, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task DeleteSubjectAsync(IInterceptorSubject subject, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
