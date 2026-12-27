using HomeBlaze.Abstractions;
using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.DataDirectories;

/// <summary>A storage container whose first load the test completes.</summary>
[InterceptorSubject]
public partial class FakeStorageSubject : IStorageContainer, IConfigurable
{
    private readonly TaskCompletionSource _initialLoad = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _initialLoadReadCount;

    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    public FakeStorageSubject()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
    }

    public StorageStatus Status => _initialLoad.Task.IsCompleted ? StorageStatus.Connected : StorageStatus.Disconnected;

    public Task InitialLoad
    {
        get
        {
            Interlocked.Increment(ref _initialLoadReadCount);
            return _initialLoad.Task;
        }
    }

    /// <summary>How often <see cref="InitialLoad"/> was read, which tells the test that a waiter has seen this storage.</summary>
    public int InitialLoadReadCount => Volatile.Read(ref _initialLoadReadCount);

    public IReadOnlyCollection<string> ChildNames => [];

    public void CompleteInitialLoad() => _initialLoad.TrySetResult();

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<BlobMetadata?> GetBlobMetadataAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Stream> ReadBlobAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task WriteBlobAsync(string path, Stream content, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task WriteBlobAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task DeleteBlobAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task AddSubjectAsync(string path, IInterceptorSubject subject, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task DeleteSubjectAsync(IInterceptorSubject subject, CancellationToken cancellationToken) => throw new NotSupportedException();
}
