using Namotion.Interceptor;

namespace HomeBlaze.Storage.Abstractions;

/// <summary>
/// Metadata about a blob in storage.
/// </summary>
public record BlobMetadata(long Size, DateTime? LastModifiedUtc);

/// <summary>
/// Interface for storage containers that manage subjects and their persistence.
/// Provides blob-level operations and subject lifecycle management.
/// </summary>
public interface IStorageContainer
{
    /// <summary>
    /// Gets the current status of the storage connection.
    /// </summary>
    StorageStatus Status { get; }

    /// <summary>
    /// Completes once the first connection attempt has ended: the storage was loaded, connecting or loading it
    /// failed, or the container was disposed or stopped before an attempt. It never faults or cancels, so read <see cref="Status"/> for the
    /// outcome. A later reconnect does not reset it.
    /// </summary>
    /// <remarks>
    /// The loaded subjects are in the tree when it completes, but their hosted services may not have started yet.
    /// </remarks>
    Task InitialLoad { get; }

    /// <summary>
    /// Gets a snapshot of the names under which the direct children of this container are stored: a subject
    /// stored as a JSON file without the file extension, any other file with its extension, and a folder
    /// with its folder name.
    /// </summary>
    IReadOnlyCollection<string> ChildNames { get; }

    /// <summary>
    /// Gets metadata about a blob at the specified path.
    /// </summary>
    /// <param name="path">The relative path to the blob.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The blob metadata, or null if the blob does not exist.</returns>
    Task<BlobMetadata?> GetBlobMetadataAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a blob from storage as a stream.
    /// </summary>
    /// <param name="path">The relative path to the blob.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A stream containing the blob content.</returns>
    Task<Stream> ReadBlobAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Writes content to a blob at the specified path.
    /// Implementations must ensure atomic writes: either the full content is written successfully,
    /// or the previous content remains intact (e.g., write to a temporary location, then rename).
    /// A crash or failure during write must not leave the blob in a corrupted partial state.
    /// The plaintext secrets of a JSON file or a page are stored in the secret store and written as references,
    /// so the written content can differ from the given one.
    /// </summary>
    /// <param name="path">The relative path to the blob.</param>
    /// <param name="content">The content to write.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="IOException">The secret store cannot be written. Nothing is written.</exception>
    /// <exception cref="UnauthorizedAccessException">The secret store cannot be written. Nothing is written.</exception>
    /// <exception cref="InvalidOperationException">A type in the content has a secret configuration property that is
    /// not a string property of a subject. Nothing is written.</exception>
    Task WriteBlobAsync(string path, Stream content, CancellationToken cancellationToken);

    /// <summary>
    /// Writes content to a blob at the specified path, atomically and with the plaintext secrets of a JSON file or a
    /// page written as references, as <see cref="WriteBlobAsync(string, Stream, CancellationToken)"/> does.
    /// </summary>
    /// <param name="path">The relative path to the blob.</param>
    /// <param name="content">The content to write. The caller may change it once the returned task has completed.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <exception cref="IOException">The secret store cannot be written. Nothing is written.</exception>
    /// <exception cref="UnauthorizedAccessException">The secret store cannot be written. Nothing is written.</exception>
    /// <exception cref="InvalidOperationException">A type in the content has a secret configuration property that is
    /// not a string property of a subject. Nothing is written.</exception>
    Task WriteBlobAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a blob from storage.
    /// </summary>
    /// <param name="path">The relative path to the blob.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task DeleteBlobAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a new subject to storage. Serializes the subject, writes the file, and registers it in the hierarchy.
    /// </summary>
    /// <param name="path">The relative path for the subject file (e.g., "mysubject.json").</param>
    /// <param name="subject">The subject to add.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task AddSubjectAsync(string path, IInterceptorSubject subject, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a subject from storage. Removes the file and unregisters it from the hierarchy.
    /// The path is resolved from the internal registry - subjects must be registered before deletion.
    /// A folder is deleted as well, but only an empty one.
    /// </summary>
    /// <param name="subject">The subject to delete.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task DeleteSubjectAsync(IInterceptorSubject subject, CancellationToken cancellationToken);
}
