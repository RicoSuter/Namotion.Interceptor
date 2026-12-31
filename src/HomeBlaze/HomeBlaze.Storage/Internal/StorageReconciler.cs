using FluentStorage.Storage;
using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Storage.Abstractions;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Metadata;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Storage.Internal;

/// <summary>
/// Brings the subject tree of a storage in line with the storage itself. A pass lists the storage once,
/// compares the listing with the index of what was applied last, loads what is new or changed, and assigns
/// the children of each changed folder once.
/// </summary>
/// <remarks>Not thread-safe. Every member runs on the <see cref="StorageWorker"/>.</remarks>
internal sealed class StorageReconciler
{
    internal const int MaximumUnfinishedNamedPathCount = 1000;

    private readonly IStore _client;
    private readonly FluentStorageContainer _storage;
    private readonly FileSubjectFactory _subjectFactory;
    private readonly ConfigurableSubjectSerializer _serializer;
    private readonly StorageIndex _index;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger? _logger;
    private readonly bool _isOnDisk;
    private readonly Action<string> _notifyChanged;

    // Cancelled when the connection ends. Nothing is assigned to the tree after that.
    private readonly CancellationToken _connectionToken;

    // What the pass that runs was asked to look at. Kept after a pass that ended before it applied its result,
    // for the pass after it. More paths than the maximum are kept as "every file".
    private IReadOnlySet<string>? _unfinishedNamedPaths;
    private bool _isEveryFileNamedByUnfinishedPass;

    // True from the move of a subject to another entry until the tree was assigned from the index.
    private bool _hasUnappliedMove;

    // Set on any thread when types were added, and by a pass that could not finish the upgrade for them.
    private volatile bool _isUpgradeRequested;

    public StorageReconciler(
        IStore client,
        FluentStorageContainer storage,
        FileSubjectFactory subjectFactory,
        ConfigurableSubjectSerializer serializer,
        StorageIndex index,
        TimeProvider timeProvider,
        ILogger? logger,
        bool isOnDisk,
        Action<string> notifyChanged,
        CancellationToken connectionToken)
    {
        _client = client;
        _storage = storage;
        _subjectFactory = subjectFactory;
        _serializer = serializer;
        _index = index;
        _timeProvider = timeProvider;
        _logger = logger;
        _isOnDisk = isOnDisk;
        _notifyChanged = notifyChanged;
        _connectionToken = connectionToken;
    }

    /// <summary>
    /// Runs one pass.
    /// </summary>
    /// <param name="namedPaths">Paths an event named. They are compared by content even when their version is unchanged.</param>
    /// <param name="allNamed">Treats every file as named, for when events were lost.</param>
    /// <param name="cancellationToken">Cancels the pass. It ends at its next storage call or between two files.</param>
    /// <exception cref="StorageUnresponsiveException">
    /// The storage did not answer in time. The pass ends without applying anything, and the next pass does the
    /// work again.
    /// </exception>
    /// <exception cref="StorageRootUnavailableException">
    /// The root of the storage could not be examined. The pass ends in the same way.
    /// </exception>
    /// <remarks>
    /// A pass that ends early leaves what it was asked to look at to the next pass, which looks at that as well.
    /// More than <see cref="MaximumUnfinishedNamedPathCount"/> paths are left as every file.
    /// </remarks>
    public async Task ReconcileAsync(IReadOnlySet<string> namedPaths, bool allNamed, CancellationToken cancellationToken)
    {
        var isEveryFileNamed = allNamed || _isEveryFileNamedByUnfinishedPass;
        if (!isEveryFileNamed && _unfinishedNamedPaths is { Count: > 0 } unfinishedNamedPaths)
        {
            namedPaths = namedPaths.Count == 0
                ? unfinishedNamedPaths
                : new HashSet<string>(unfinishedNamedPaths.Concat(namedPaths), StringComparer.Ordinal);
        }

        // Bounded: while no pass finishes, every event adds its paths, also those of files that are long gone.
        var isKeptAsEveryFile = isEveryFileNamed || namedPaths.Count > MaximumUnfinishedNamedPathCount;
        _unfinishedNamedPaths = isKeptAsEveryFile ? null : namedPaths;
        _isEveryFileNamedByUnfinishedPass = isKeptAsEveryFile;

        var listing = await ListAsync(cancellationToken);
        var movableEntries = RemoveMissingEntries(listing);

        // In the order of the paths, so that files are loaded in the same order in every pass.
        var paths = new string[listing.Count];
        listing.Keys.CopyTo(paths, 0);
        Array.Sort(paths, StringComparer.Ordinal);

        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var listed = listing[path];

            if (listed.IsFolder)
            {
                if (!_index.TryGet(listed.Path, out _))
                {
                    _index.Set(new StorageEntry { Path = listed.Path, IsFolder = true });
                }

                continue;
            }

            try
            {
                var isChanged = !_index.TryGet(listed.Path, out var entry) || entry.Version != listed.Version ||
                                isEveryFileNamed || namedPaths.Contains(listed.Path);
                if (StorageMetadataPath.IsMetadataFile(listed.Path))
                {
                    if (isChanged)
                    {
                        await LoadMetadataAsync(listed, entry, cancellationToken);
                    }
                }
                // Neither a subject nor metadata: on a file system that ignores case, it is the metadata file of a subject.
                // Its entry has no subject, so a new version is no change of the tree.
                else if (StorageMetadataPath.IsReservedSubjectPath(listed.Path))
                {
                    if (entry is null || entry.Version != listed.Version)
                    {
                        _logger?.LogWarning(
                            "Ignoring {Path}: rename it to end with .metadata.json in lower case to make it a metadata file",
                            listed.Path);
                        if (entry is null)
                        {
                            _index.Set(new StorageEntry { Path = listed.Path, IsFolder = false, Version = listed.Version });
                        }
                        else
                        {
                            entry.Version = listed.Version;
                        }
                    }
                }
                else if (entry?.Subject != null)
                {
                    if (isChanged)
                    {
                        await RefreshAsync(entry, listed.Version, content: null, cancellationToken);
                    }
                }
                else if (isChanged || (entry is { IsKeyTaken: true } && IsKeyFree(entry.Parent, entry.Key!)))
                {
                    await AddAsync(listed, movableEntries, cancellationToken);
                }
            }
            // By the token and not by the kind of exception: subject code that gives up throws a cancellation of
            // its own. A storage that is unresponsive or whose root cannot be examined ends the pass, because
            // every file after this one would fail as well. Another storage in that state, such as one that is
            // a file of this one, fails only its file.
            catch (Exception exception) when (!IsFailureOfOwnStorage(exception) && !cancellationToken.IsCancellationRequested)
            {
                _logger?.LogWarning(exception, "Failed to load: {Path}", listed.Path);
                RecordFailure(listed, exception);
            }
        }

        if (_isUpgradeRequested)
        {
            await UpgradeAsync(cancellationToken);
        }

        Apply();

        _unfinishedNamedPaths = null;
        _isEveryFileNamedByUnfinishedPass = false;
    }

    /// <summary>Makes the next pass load the files that types added meanwhile make a difference for. Can be called on any thread.</summary>
    public void RequestUpgrade() => _isUpgradeRequested = true;

    /// <summary>Whether the upgrade for added types is left to the next pass, such as for a file that was in use.</summary>
    public bool IsUpgradeRequested => _isUpgradeRequested;

    // Creates the subject of every placeholder with a type name again and replaces it when its type can be created now,
    // sets the values that a subject skipped and that can be applied now, gives a file of an added extension its subject, and
    // parses the pages again with a block whose type is loaded now.
    private async Task UpgradeAsync(CancellationToken cancellationToken)
    {
        // Before the entries are read, so that types added meanwhile get a pass of their own.
        _isUpgradeRequested = false;

        // A copy: an upgraded placeholder replaces its entry.
        foreach (var entry in _index.Entries.ToArray())
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Invalid JSON has no type to wait for; a change of the file creates it again.
                if (entry.Subject is UnknownSubject { TypeName.Length: > 0 })
                {
                    var content = await ReadAsync(entry.Path, cancellationToken);

                    // Converted only now, because the secrets of a type are known once it is loaded.
                    var converted = await ConvertSecretsAsync(
                        entry.Path, content, StorageHash.Compute(content), entry.Version, cancellationToken);
                    if (!await ApplyContentAsync(entry, converted.Version, converted.Hash, converted.Text, cancellationToken))
                    {
                        entry.Hash = converted.Hash;
                        entry.Version = converted.Version;
                    }
                }
                else if (entry.SkippedProperties.Any(property => _serializer.CanApplySkipped(property)))
                {
                    await ApplySkippedPropertiesAsync(entry, cancellationToken);
                }
                // A plugin can add the type of a file extension as well.
                else if (entry.Subject is GenericFile && _subjectFactory.HasFileType(entry.Path))
                {
                    await AddAsync(new StorageListing(entry.Path, IsFolder: false, entry.Version), [], cancellationToken);
                    _logger?.LogInformation("Replaced the subject of: {Path}", entry.Path);
                }
                else if (entry.Subject is MarkdownFile page && page.UnresolvedSubjectTypeNames.Any(_subjectFactory.IsTypeLoaded))
                {
                    var content = await ReadAsync(entry.Path, cancellationToken);
                    var converted = IsConvertible(entry.Path)
                        ? await ConvertSecretsAsync(entry.Path, content, StorageHash.Compute(content), entry.Version, cancellationToken)
                        : new ConvertedContent(content, DecodeText(content), StorageHash.Compute(content), entry.Version);

                    // A load that fails half way has changed the page, which then holds neither content.
                    entry.Hash = null;
                    await page.OnFileChangedAsync(converted.Text, cancellationToken);
                    entry.Hash = converted.Hash;
                    entry.Version = converted.Version;
                    _logger?.LogInformation("Reloaded for added types: {Path}", entry.Path);
                }
            }
            catch (Exception exception) when (IsFailureOfOwnStorage(exception) || cancellationToken.IsCancellationRequested)
            {
                _isUpgradeRequested = true;
                throw;
            }
            catch (Exception exception)
            {
                _logger?.LogWarning(exception, "Failed to load for added types: {Path}", entry.Path);

                // Often over by the next pass, such as a file its writer still holds.
                if (exception is IOException)
                {
                    _isUpgradeRequested = true;
                }
            }
        }
    }

    // Not the whole file again: that would reset changes that are not saved yet and replace the subjects in the other
    // properties.
    private async Task ApplySkippedPropertiesAsync(StorageEntry entry, CancellationToken cancellationToken)
    {
        var content = await ReadAsync(entry.Path, cancellationToken);
        if (DecodeText(content) != entry.AppliedConfiguration)
        {
            // Edited since: a pass applies the edit, with the added types.
            _notifyChanged(entry.Path);
            return;
        }

        // Converted only now, because the secrets of a type are known once it is loaded.
        var converted = await ConvertSecretsAsync(entry.Path, content, StorageHash.Compute(content), entry.Version, cancellationToken);
        entry.AppliedConfiguration = converted.Text;
        entry.Version = converted.Version;

        var skippedCount = entry.SkippedProperties.Count;
        using (ExecutionContext.SuppressFlow())
        {
            entry.SkippedProperties = _serializer.ApplySkipped(entry.Subject!, converted.Text, entry.SkippedProperties);
        }

        _subjectFactory.LogSkippedProperties(_storage, entry.Path, entry.SkippedProperties);
        if (entry.SkippedProperties.Count < skippedCount)
        {
            // As in ApplyContentAsync: without a hash until the subject has applied its configuration.
            entry.Hash = null;
            await ((IConfigurable)entry.Subject!).ApplyConfigurationAsync(cancellationToken);
            _logger?.LogInformation("Applied the values of added types: {Path}", entry.Path);
        }

        entry.Hash = converted.Hash;
    }

    private bool IsFailureOfOwnStorage(Exception exception)
        => exception switch
        {
            StorageUnresponsiveException unresponsive => ReferenceEquals(unresponsive.Storage, _client),
            StorageRootUnavailableException unavailable => ReferenceEquals(unavailable.Storage, _client),
            _ => false
        };

    /// <summary>
    /// Builds the children of every folder from the index and assigns those that changed, then passes the content
    /// of the metadata files on to what they describe. Does nothing when no entry was added, replaced or removed
    /// since the last time it completed.
    /// </summary>
    public void Apply()
    {
        if (!_index.HasUnappliedChanges)
        {
            return;
        }

        var childrenByFolder = new Dictionary<string, Dictionary<string, IInterceptorSubject>>(StringComparer.Ordinal)
        {
            [string.Empty] = new()
        };

        // Placed entries go first, so one that is in the tree never loses its key to a newcomer.
        // Within each group a folder comes before what is inside it.
        var candidates = _index.Entries
            .Where(entry => entry.IsFolder || entry.Subject != null)
            .OrderBy(entry => !entry.IsPlaced)
            .ThenBy(entry => StoragePath.GetDepth(entry.Path))
            .ThenBy(entry => !entry.IsFolder)
            .ThenBy(entry => entry.Path, StringComparer.Ordinal)
            .ToList();

        List<StorageEntry>? newlyPlacedEntries = null;
        foreach (var entry in candidates)
        {
            // An entry never gets another subject, so the key it holds or asked for is still its key.
            var key = entry.Key ?? (entry.IsFolder ? StoragePath.GetName(entry.Path) : GetChildKey(entry.Path, entry.Subject!));
            if (!childrenByFolder.TryGetValue(entry.Parent, out var siblings) || siblings.ContainsKey(key))
            {
                if (!entry.IsKeyTaken)
                {
                    _logger?.LogWarning("Skipping '{Path}': key \"{Key}\" is taken or its folder is not placed", entry.Path, key);
                }

                _subjectFactory.Release(entry.Subject);

                entry.Key = key;
                entry.Subject = null;
                entry.AppliedConfiguration = null;
                entry.SkippedProperties = [];
                continue;
            }

            if (!entry.IsPlaced)
            {
                (newlyPlacedEntries ??= []).Add(entry);
            }

            if (entry.IsFolder)
            {
                entry.Subject ??= new VirtualFolder(_storage, entry.Path + "/");
                childrenByFolder[entry.Path] = new Dictionary<string, IInterceptorSubject>();
            }

            siblings.Add(key, entry.Subject!);
            entry.Key = key;
        }

        // Deepest first, the root last: a new folder is attached with its children already in place.
        var folders = childrenByFolder.Keys
            .OrderByDescending(path => path.Length == 0 ? -1 : StoragePath.GetDepth(path))
            .ToList();

        // The connection that follows an ended one owns the tree.
        _connectionToken.ThrowIfCancellationRequested();

        // Without the flow of this item: work that a lifecycle handler starts here would otherwise count as
        // part of the item, and its calls into the storage would be refused for as long as the item runs.
        using (ExecutionContext.SuppressFlow())
        {
            // When a subject moved, everything is added before anything is removed: one assignment detaches
            // before it attaches, which would stop and restart the subject.
            if (_hasUnappliedMove)
            {
                var placedSubjects = new HashSet<IInterceptorSubject>(
                    childrenByFolder.Values.SelectMany(children => children.Values), ReferenceEqualityComparer.Instance);

                // Added in two steps. In the first a subject that moves away keeps its key: its new holder
                // would detach it there, before the folder it moves to is assigned. The second gives the key
                // to that holder, so a folder that takes over a key is attached with what moved into it
                // before that is removed from where it was.
                foreach (var isKeyKeptByMovedSubject in (ReadOnlySpan<bool>)[true, false])
                {
                    foreach (var folder in folders)
                    {
                        var union = new Dictionary<string, IInterceptorSubject>(GetChildren(folder));
                        foreach (var (key, subject) in childrenByFolder[folder])
                        {
                            if (!isKeyKeptByMovedSubject || !union.TryGetValue(key, out var current) || !placedSubjects.Contains(current))
                            {
                                union[key] = subject;
                            }
                        }

                        AssignChildren(folder, union);
                    }
                }
            }

            foreach (var folder in folders)
            {
                AssignChildren(folder, childrenByFolder[folder]);
            }

            // A storage that has left the context, such as one whose file was deleted while this pass ran, no
            // longer attaches what is assigned to it. Nothing would ever detach those subjects.
            if (newlyPlacedEntries != null)
            {
                foreach (var entry in newlyPlacedEntries)
                {
                    _subjectFactory.Release(entry.Subject);
                }
            }

            // After the assignment, so that every subject it placed is registered and can take its metadata.
            ApplyMetadata();
        }

        // Only here: an assignment that throws leaves the rest of the tree to the next call.
        _index.MarkApplied();
        _hasUnappliedMove = false;
    }

    /// <summary>
    /// Passes the content of the metadata files on to what they describe: the root, every placed folder, and the
    /// subject of every placed JSON file with what is inside it, which only when the file or the subject changed since
    /// it was applied. A file that could not be read counts as none.
    /// </summary>
    private void ApplyMetadata()
    {
        _storage.ApplyMetadata(FindMetadata(StorageMetadataPath.GetFolderFilePath(string.Empty)));
        foreach (var entry in _index.Entries)
        {
            if (!entry.IsPlaced)
            {
                continue;
            }

            if (entry.Subject is VirtualFolder folder)
            {
                folder.ApplyMetadata(FindMetadata(StorageMetadataPath.GetFolderFilePath(entry.Path)));
            }
            // A storage that this one holds keeps its metadata in its own root file.
            else if (entry.HasSidecar && entry.Subject is not IMetadataStore)
            {
                var file = FindMetadata(StorageMetadataPath.GetSubjectFilePath(entry.Path)) ?? StorageMetadataFile.Empty;
                if (!ReferenceEquals(entry.AppliedMetadata, file))
                {
                    _storage.MetadataStore.Applier.Apply(entry.Subject!, file);
                    entry.AppliedMetadata = file;
                }
            }
        }
    }

    // What the index holds for the metadata file at the path; null without one, and for one that could not be read.
    private StorageMetadataFile? FindMetadata(string path)
        => _index.TryGet(path, out var entry) ? entry.Metadata : null;

    /// <summary>
    /// Reads the content of a metadata file from the storage, which may be no metadata; null for a file that does not
    /// exist.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The path is a folder, on disk or in the index, its folder is gone, or the index holds the file in another case
    /// under a name that is not a metadata file.
    /// </exception>
    public async Task<byte[]?> ReadMetadataFileAsync(string path, CancellationToken cancellationToken)
    {
        if (_index.TryGet(path, out var entry) && entry.IsFolder)
        {
            throw new StorageRefusedException($"'{path}' is a folder and not a metadata file.");
        }

        // On a file system that ignores case, a misnamed file would be read and written here, and a pass ignores it. A
        // metadata file in another case is that of another subject or folder on a file system that respects case, but
        // only while the index holds what it describes, in exact case: deriving the described path from the metadata
        // file's own name would rebuild it with a lower case extension, which misses a subject whose own extension
        // is not lower case even though it is still JSON (see StoragePath.IsJson).
        foreach (var candidate in _index.Entries)
        {
            if (candidate.Path != path &&
                string.Equals(candidate.Path, path, StringComparison.OrdinalIgnoreCase) &&
                !(StorageMetadataPath.IsMetadataFile(candidate.Path) && DescribesEntryInStorage(candidate.Path)))
            {
                throw new StorageRefusedException($"Rename '{candidate.Path}' to '{StoragePath.GetName(path)}' to make it the metadata file, then try again.");
            }
        }

        var folder = StoragePath.GetParent(path);
        if (await IsFolderGoneAsync(folder, cancellationToken))
        {
            throw new StorageRefusedException($"The folder '{folder}' is no longer in the storage.");
        }

        // From the storage rather than the index, so that a write keeps an edit that no pass has seen yet, also of a
        // file that the index does not hold.
        var content = await TryReadAsync(path, cancellationToken);
        if (content is null)
        {
            // The disk client reads a directory as a file that does not exist, and a write to it fails as access denied.
            return await IsDirectoryOnDiskAsync(path, cancellationToken)
                ? throw StorageMetadataWriter.CreateUnreadableException(path)
                : null;
        }

        return content;
    }

    // Whether a subject or folder of the index has the path as its metadata file, in exact case. Used only for a
    // candidate that already differs from the path asked for only in case, which is rare.
    private bool DescribesEntryInStorage(string metadataPath)
    {
        foreach (var entry in _index.Entries)
        {
            if ((entry.HasSidecar && StorageMetadataPath.GetSubjectFilePath(entry.Path) == metadataPath) ||
                (entry.IsFolder && StorageMetadataPath.GetFolderFilePath(entry.Path) == metadataPath))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Checks whether a folder of the index is gone from a storage on disk, where reading, writing or deleting a
    /// path in a folder that does not exist creates that folder. Ask before such a call for a path in a folder
    /// that a pass has not looked at since.
    /// </summary>
    public async Task<bool> IsFolderGoneAsync(string folder, CancellationToken cancellationToken)
        => _isOnDisk && folder.Length > 0 && !await IsDirectoryOnDiskAsync(folder, cancellationToken);

    // By a listing, which neither creates a folder nor reads a directory as a file that does not exist, as reading does.
    private async Task<bool> IsDirectoryOnDiskAsync(string path, CancellationToken cancellationToken)
    {
        if (!_isOnDisk)
        {
            return false;
        }

        var blobs = await _client.ListObjects(new StorageListOptions { FolderPath = StoragePath.GetParent(path) }, cancellationToken);
        return blobs.Any(blob => blob.IsFolder && blob.FullPath == path);
    }

    /// <summary>
    /// Checks whether a new subject at the path could be placed: its key is free in its folder, or, when that
    /// folder is not in the tree, the name of the folder is free where it would be placed.
    /// </summary>
    public bool IsKeyFree(string path, IInterceptorSubject subject)
        => IsKeyFree(StoragePath.GetParent(path), GetChildKey(path, subject));

    /// <summary>
    /// Releases every subject of the index that never reached the tree, for when the connection has ended or
    /// the storage was stopped, and no pass will place them. Their entries are left as those of files that
    /// were not loaded.
    /// </summary>
    public void ReleaseUnplacedSubjects()
    {
        foreach (var entry in _index.Entries)
        {
            _subjectFactory.Release(entry.Subject);

            // Kept, an operation after a stop would place the subject and attach again what was released
            // here. Not for a subject that moved: the tree still holds it, and it was not released.
            if (entry is { IsPlaced: false, Subject: not null } && entry.Subject.GetReferenceCount() == 0)
            {
                entry.Subject = null;
                entry.Version = default;
                entry.Hash = null;
                entry.AppliedConfiguration = null;
                entry.SkippedProperties = [];
            }
        }
    }

    public async Task<StorageVersion> GetVersionAsync(string path, CancellationToken cancellationToken)
    {
        var blob = await _client.GetObjectInfo(path, cancellationToken);
        return blob == null ? default : new StorageVersion(blob.Size ?? 0, blob.DateModified);
    }

    /// <summary>
    /// Brings the subject of a file in line with content that was just written to the file, and records the
    /// version and the hash of the file. A subject that the content replaces is placed in the tree.
    /// </summary>
    /// <returns>True when the content replaced the subject.</returns>
    public async Task<bool> RefreshWrittenAsync(StorageEntry entry, byte[] content, CancellationToken cancellationToken)
    {
        // Taken before the subject reads the file: taken after, it could be of a later content than the subject has.
        var version = await GetVersionAsync(entry.Path, cancellationToken);
        if (!await RefreshAsync(entry, version, content, cancellationToken))
        {
            return false;
        }

        Apply();
        return true;
    }

    // A placeholder has the key of the subject that replaces it, so that the replacement takes its place.
    private static string GetChildKey(string path, IInterceptorSubject subject)
        => subject is IConfigurable or UnknownSubject && StoragePath.IsJson(path)
            ? Path.GetFileNameWithoutExtension(path)
            : StoragePath.GetName(path);

    private bool IsKeyFree(string parent, string key)
    {
        while (parent.Length > 0)
        {
            if (_index.TryGet(parent, out var folder))
            {
                if (!folder.IsFolder)
                {
                    return false;
                }

                if (folder.IsPlaced)
                {
                    break;
                }
            }

            key = StoragePath.GetName(parent);
            parent = StoragePath.GetParent(parent);
        }

        foreach (var entry in _index.Entries)
        {
            if (entry.IsPlaced && entry.Key == key && entry.Parent == parent)
            {
                return false;
            }
        }

        return true;
    }

    private async Task<Dictionary<string, StorageListing>> ListAsync(CancellationToken cancellationToken)
    {
        var blobs = await _client.ListObjects(new StorageListOptions { Recurse = true }, cancellationToken);

        var listing = new Dictionary<string, StorageListing>(blobs.Count, StringComparer.Ordinal);
        foreach (var blob in blobs)
        {
            // FluentStorage normalizes the full path to the format of StoragePath.
            var path = blob.FullPath;
            if (path.Length == 0 || StoragePathFilter.IsIgnored(path))
            {
                continue;
            }

            // A directory named .metadata.json, which the path filter cannot tell from the file, would shadow it.
            if (blob.IsFolder && string.Equals(StoragePath.GetName(path), StorageMetadataPath.FolderFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var version = blob.IsFolder ? default : new StorageVersion(blob.Size ?? 0, blob.DateModified);
            listing[path] = new StorageListing(path, blob.IsFolder, version);
        }

        // Not every backend lists the folders of its files.
        HashSet<string>? missingFolders = null;
        var listedPaths = listing.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var path in listing.Keys)
        {
            for (var parent = StoragePath.GetParent(path.AsSpan());
                 parent.Length > 0 && !listedPaths.ContainsKey(parent);
                 parent = StoragePath.GetParent(parent))
            {
                missingFolders ??= new HashSet<string>(StringComparer.Ordinal);
                missingFolders.GetAlternateLookup<ReadOnlySpan<char>>().Add(parent);
            }
        }

        if (missingFolders != null)
        {
            foreach (var folder in missingFolders)
            {
                listing[folder] = new StorageListing(folder, true, default);
            }
        }

        return listing;
    }

    /// <summary>
    /// Removes the entries that are gone or changed kind, and returns those of them whose configurable subject
    /// is in the tree by content hash: a new file with the same content can be the same subject under a new
    /// path. A subject of the others that never reached the tree is released.
    /// </summary>
    private Dictionary<string, List<StorageEntry>> RemoveMissingEntries(Dictionary<string, StorageListing> listing)
    {
        var movableEntries = new Dictionary<string, List<StorageEntry>>(StringComparer.Ordinal);

        List<StorageEntry>? missingEntries = null;
        foreach (var entry in _index.Entries)
        {
            if (!listing.TryGetValue(entry.Path, out var listed) || listed.IsFolder != entry.IsFolder)
            {
                (missingEntries ??= []).Add(entry);
            }
        }

        if (missingEntries == null)
        {
            return movableEntries;
        }

        foreach (var entry in missingEntries)
        {
            _index.Remove(entry.Path);

            if (entry is { IsFolder: false, Subject: IConfigurable, Hash: not null } && entry.Subject.GetReferenceCount() > 0)
            {
                if (!movableEntries.TryGetValue(entry.Hash, out var entries))
                {
                    movableEntries[entry.Hash] = entries = [];
                }

                entries.Add(entry);
            }
            else
            {
                _subjectFactory.Release(entry.Subject);
            }
        }

        return movableEntries;
    }

    private async Task AddAsync(
        StorageListing listed,
        Dictionary<string, List<StorageEntry>> movableEntries,
        CancellationToken cancellationToken)
    {
        var entry = new StorageEntry { Path = listed.Path, IsFolder = false, Version = listed.Version };

        if (StoragePath.IsJson(listed.Path))
        {
            var content = await ReadAsync(listed.Path, cancellationToken);
            var hash = StorageHash.Compute(content);

            // More than one candidate cannot be told apart, so none of them is moved.
            // Only into another folder: the registry keeps the old key of a subject that is re-keyed within one dictionary.
            // On the hash of the content as read: a moved file has the content of its entry.
            if (movableEntries.Remove(hash, out var candidates) && candidates.Count == 1 &&
                candidates[0].Parent != entry.Parent)
            {
                entry.Hash = hash;
                entry.Subject = candidates[0].Subject;
                entry.AppliedConfiguration = candidates[0].AppliedConfiguration;
                entry.SkippedProperties = candidates[0].SkippedProperties;
                _hasUnappliedMove = true;
            }
            else
            {
                var converted = await ConvertSecretsAsync(listed.Path, content, hash, entry.Version, cancellationToken);
                entry.Hash = converted.Hash;
                entry.Version = converted.Version;
                entry.Subject = CreateFromJson(listed.Path, converted.Text, entry.Version, out var skipped);
                entry.SkippedProperties = skipped;
                entry.AppliedConfiguration = entry.Subject is IConfigurable ? converted.Text : null;
            }
        }
        else
        {
            var subject = _subjectFactory.CreateFile(_storage, StoragePath.ToFullPath(listed.Path));
            if (subject is GenericFile genericFile)
            {
                SetMetadata(genericFile, listed.Version);
            }
            else if (subject is MarkdownFile page && IsConvertible(listed.Path))
            {
                // Read and converted here, so that the page parses the text whose hash is recorded.
                var content = await ReadAsync(listed.Path, cancellationToken);
                var converted = await ConvertSecretsAsync(listed.Path, content, StorageHash.Compute(content), entry.Version, cancellationToken);
                entry.Hash = converted.Hash;
                entry.Version = converted.Version;
                SetMetadata(page, listed.Version);
                await page.OnFileChangedAsync(converted.Text, cancellationToken);
            }
            else
            {
                // Hashed before the subject reads the file, so the hash is never of a later content than the subject has.
                entry.Hash = await ComputeHashAsync(listed.Path, cancellationToken);
                if (subject is IStorageFile file)
                {
                    SetMetadata(file, listed.Version);
                    await file.OnFileChangedAsync(cancellationToken);
                }
            }

            entry.Subject = subject;
        }

        _index.Set(entry);
    }

    /// <summary>
    /// Reads a metadata file into its entry. A file whose content is not valid metadata is logged and recorded with
    /// no metadata, so that the next pass waits for another change of it.
    /// </summary>
    private async Task LoadMetadataAsync(StorageListing listed, StorageEntry? entry, CancellationToken cancellationToken)
    {
        var content = await ReadAsync(listed.Path, cancellationToken);
        var hash = StorageHash.Compute(content);
        if (entry != null && entry.Hash == hash)
        {
            entry.Version = listed.Version;
            return;
        }

        if (!StorageMetadataFile.TryParse(content, out var metadata, out var error))
        {
            _logger?.LogWarning(error, "Ignoring a metadata file that is not valid: {Path}", listed.Path);
        }
        else
        {
            if (metadata.HoldsSubjectType)
            {
                _logger?.LogWarning(
                    "The metadata file {Path} looks like a subject file; files named *.metadata.json are metadata files and are not loaded as subjects",
                    listed.Path);
            }

            foreach (var duplicatePath in metadata.DuplicatePaths)
            {
                _logger?.LogWarning(
                    "The metadata file {Path} has another entry for the target of {Entry} before it; that one applies",
                    listed.Path, duplicatePath);
            }
        }

        // Replaced rather than changed: the index then marks the tree as unapplied, and Apply passes the metadata on.
        _index.Set(new StorageEntry
        {
            Path = listed.Path,
            IsFolder = false,
            Version = listed.Version,
            Hash = hash,
            Metadata = metadata
        });
    }

    /// <summary>
    /// Replaces the plaintext secrets of a JSON file or page by references and writes the converted content back, while
    /// the file still has the content that was converted.
    /// </summary>
    /// <returns>
    /// The content to continue with, its text, hash and version: the converted content once it is written, without a
    /// version, else the given content with its hash and version. Without a version the next pass compares the file by
    /// its hash, which also finds an edit made right after the write-back.
    /// </returns>
    private async Task<ConvertedContent> ConvertSecretsAsync(
        string path, byte[] content, string hash, StorageVersion version, CancellationToken cancellationToken)
    {
        var isExact = _storage.TryDecodeExact(path, content, out var text, out var encoding, out var hasByteOrderMark);
        var unchanged = new ConvertedContent(content, text, hash, version);
        if (!isExact)
        {
            return unchanged;
        }

        string convertedText;
        try
        {
            if (!_storage.TryConvertSecrets(path, text, out convertedText))
            {
                return unchanged;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger?.LogWarning(exception, "The plaintext secrets of {Path} could not be moved to the secret store and stay in the file.", path);
            return unchanged;
        }
        catch (InvalidOperationException exception)
        {
            // Also a secret configuration property that is not a string property of a subject, which the message names.
            _logger?.LogWarning(exception, "The plaintext secrets of {Path} could not be converted and stay in the file.", path);
            return unchanged;
        }

        var converted = StorageText.Encode(convertedText, encoding, hasByteOrderMark);
        try
        {
            // Narrows the window for an edit made since the read; the store client has no conditional write to close it.
            var current = await TryReadAsync(path, cancellationToken);
            if (current is null || !current.AsSpan().SequenceEqual(content))
            {
                _notifyChanged(path);
                return unchanged;
            }

            // Not disposed when the write fails, see TimeLimitedStore.
            var stream = new MemoryStream(converted);
            await _client.SetObject(path, stream, append: false, cancellationToken: cancellationToken);
            await stream.DisposeAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The write can have reached the storage, so a pass reads the file again.
            _logger?.LogWarning(exception, "The converted secrets of {Path} could not be written back; the file keeps its plaintext until it changes again.", path);
            _notifyChanged(path);
            return unchanged;
        }

        _logger?.LogInformation("Moved the plaintext secrets of {Path} to the secret store.", path);
        return new ConvertedContent(converted, convertedText, StorageHash.Compute(converted), default);
    }

    /// <summary>Gets whether the plaintext secrets of the file are converted: those of a JSON file other than metadata, and of a page.</summary>
    internal static bool IsConvertible(string path)
        => (StoragePath.IsJson(path) && !StorageMetadataPath.IsMetadataFile(path)) ||
           StoragePath.IsMarkdown(path);

    private IInterceptorSubject CreateFromJson(
        string path, string json, StorageVersion version, out IReadOnlyCollection<SkippedConfigurationProperty> skipped)
    {
        var subject = _subjectFactory.CreateFromJson(_storage, StoragePath.ToFullPath(path), json, out skipped);
        if (subject is IStorageFile file and (JsonFile or UnknownSubject))
        {
            SetMetadata(file, version);
        }

        return subject;
    }

    /// <summary>
    /// Brings the subject of an entry in line with its file, and records the version and the hash of the file.
    /// </summary>
    /// <param name="entry">An entry with a subject.</param>
    /// <param name="version">The version of the file as the storage reports it.</param>
    /// <param name="content">The content of the file when the caller has it. Otherwise it is read from the storage.</param>
    /// <param name="cancellationToken">Cancels the refresh.</param>
    /// <returns>
    /// True when the content made the file something else, so that a new entry with another subject replaced
    /// the given one. <see cref="Apply"/> then exchanges the subjects in the tree.
    /// </returns>
    private async Task<bool> RefreshAsync(
        StorageEntry entry, StorageVersion version, byte[]? content, CancellationToken cancellationToken)
    {
        if (entry.Subject is GenericFile genericFile)
        {
            // Holds nothing but size and time, so there is no content to compare.
            SetMetadata(genericFile, version);
            entry.Version = version;
            return false;
        }

        string hash;
        if (entry.Subject is MarkdownFile page && (content != null || IsConvertible(entry.Path)))
        {
            var isReadHere = content == null;
            content ??= await ReadAsync(entry.Path, cancellationToken);
            hash = StorageHash.Compute(content);
            SetMetadata(page, version);

            // Only for content read here that changed: the page parses what a write through the storage wrote.
            string? text = null;
            if (isReadHere && hash != entry.Hash)
            {
                (content, text, hash, version) = await ConvertSecretsAsync(entry.Path, content, hash, version, cancellationToken);
            }

            if (hash != entry.Hash)
            {
                // A load that fails half way has changed the subject, which then holds neither content.
                entry.Hash = null;

                await page.OnFileChangedAsync(text ?? DecodeText(content), cancellationToken);
                _logger?.LogInformation("Reloaded: {Path}", entry.Path);
            }
        }
        else if (entry.Subject is IStorageFile file and not (JsonFile or UnknownSubject))
        {
            // The subject reads the file itself, so its bytes are only hashed here.
            hash = content != null ? StorageHash.Compute(content) : await ComputeHashAsync(entry.Path, cancellationToken);
            SetMetadata(file, version);
            if (hash != entry.Hash)
            {
                // A load that fails half way has changed the subject, which then holds neither content.
                entry.Hash = null;

                await file.OnFileChangedAsync(cancellationToken);
                _logger?.LogInformation("Reloaded: {Path}", entry.Path);
            }
        }
        else
        {
            var isReadHere = content == null;
            content ??= await ReadAsync(entry.Path, cancellationToken);
            hash = StorageHash.Compute(content);

            // Only for content read here that changed: a write through the storage was converted before it was written.
            string? text = null;
            if (isReadHere && hash != entry.Hash && IsConvertible(entry.Path))
            {
                (content, text, hash, version) = await ConvertSecretsAsync(entry.Path, content, hash, version, cancellationToken);
            }

            if (hash != entry.Hash && await ApplyContentAsync(entry, version, hash, text ?? DecodeText(content), cancellationToken))
            {
                return true;
            }

            if (entry.Subject is IStorageFile storageFile and (JsonFile or UnknownSubject))
            {
                SetMetadata(storageFile, version);
            }
        }

        entry.Hash = hash;
        entry.Version = version;
        return false;
    }

    /// <summary>
    /// Applies changed content to the subject of a file whose subject is made from its text.
    /// </summary>
    /// <returns>True when a new entry with another subject replaced the given one.</returns>
    private async Task<bool> ApplyContentAsync(
        StorageEntry entry, StorageVersion version, string hash, string json, CancellationToken cancellationToken)
    {
        // Text that is not valid JSON fails here for a configurable subject, which then keeps what it has:
        // a file that is being written is no reason to stop a device.
        if (entry.Subject is IConfigurable configurable && (!StoragePath.IsJson(entry.Path) || CanUpdateInPlace(entry, json)))
        {
            // From here on the subject holds neither content until the configuration is applied. Not earlier:
            // text that was rejected above has not touched the subject.
            entry.Hash = null;

            // Can attach nested subjects, see the creation of a subject from JSON.
            using (ExecutionContext.SuppressFlow())
            {
                var skipped = new List<SkippedConfigurationProperty>();
                // Replaced rather than updated: a key that the file no longer has gets its default, as after a restart.
                _serializer.ReplaceConfiguration(entry.Subject, json, entry.SkippedProperties, skipped.Add);
                _subjectFactory.LogSkippedProperties(_storage, entry.Path, skipped);
                entry.SkippedProperties = skipped;
                entry.AppliedConfiguration = StoragePath.IsJson(entry.Path) ? json : null;
            }

            await configurable.ApplyConfigurationAsync(cancellationToken);
            _logger?.LogInformation("Reloaded: {Path}", entry.Path);
            return false;
        }

        if (!StoragePath.IsJson(entry.Path))
        {
            return false;
        }

        // The file is something else now: a plain file that became a subject, a subject of another type, or a
        // subject that became a plain file. Only a plain file that stays one keeps its instance.
        var subject = CreateFromJson(entry.Path, json, version, out var skippedProperties);
        if (subject is JsonFile && entry.Subject is JsonFile)
        {
            return false;
        }

        // A placeholder that stays one takes over the type name and the reason, so that the tree does not change.
        if (subject is UnknownSubject candidate && entry.Subject is UnknownSubject placeholder)
        {
            placeholder.TypeName = candidate.TypeName;
            placeholder.Reason = candidate.Reason;
            return false;
        }

        _subjectFactory.Release(entry.Subject);

        _index.Set(new StorageEntry
        {
            Path = entry.Path,
            IsFolder = false,
            Version = version,
            Hash = hash,
            Subject = subject,
            AppliedConfiguration = subject is IConfigurable ? json : null,
            SkippedProperties = skippedProperties
        });
        _logger?.LogInformation("Replaced the subject of: {Path}", entry.Path);
        return true;
    }

    private static bool CanUpdateInPlace(StorageEntry entry, string json) =>
        FileSubjectFactory.DescribesTypeOf(entry.Subject!, json) &&
        ConfigurationUpdatePolicy.CanUpdateInPlace(
            entry.Subject!.GetType(), json, entry.AppliedConfiguration, null, ConfigurationNaming.JsonProperty, replaces: true);

    private static void SetMetadata(IStorageFile file, StorageVersion version)
    {
        file.FileSize = version.Size;
        file.LastModified = version.Modified?.UtcDateTime ?? file.LastModified;
    }

    private void RecordFailure(StorageListing listed, Exception exception)
    {
        // Recording the version makes the next pass wait for another change instead of failing again on every
        // pass. Not after an IO error: that is often over by the next pass, such as a file its writer still holds.
        var version = exception is IOException ? default : listed.Version;

        // A subject that is in the tree stays there with what it has, and so does metadata that was read before.
        if (_index.TryGet(listed.Path, out var entry) && (entry.Subject != null || entry.IsMetadata))
        {
            entry.Version = version;
            return;
        }

        _index.Set(new StorageEntry { Path = listed.Path, IsFolder = false, Version = version });
    }

    private Dictionary<string, IInterceptorSubject> GetChildren(string folder)
        => folder.Length == 0
            ? _storage.Children
            : ((VirtualFolder)GetEntry(folder).Subject!).Children;

    private void AssignChildren(string folder, Dictionary<string, IInterceptorSubject> children)
    {
        var current = GetChildren(folder);
        if (current.Count == children.Count &&
            children.All(pair => current.TryGetValue(pair.Key, out var subject) && ReferenceEquals(subject, pair.Value)))
        {
            return;
        }

        if (folder.Length == 0)
        {
            _storage.Children = children;
        }
        else
        {
            ((VirtualFolder)GetEntry(folder).Subject!).Children = children;
        }
    }

    private StorageEntry GetEntry(string path)
        => _index.TryGet(path, out var entry)
            ? entry
            : throw new InvalidOperationException($"No entry for '{path}'.");

    /// <summary>
    /// Hashes the file without holding its content in memory.
    /// </summary>
    private async Task<string> ComputeHashAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = await OpenReadAsync(path, cancellationToken);
        var hashing = StorageHash.ComputeAsync(stream, cancellationToken);
        await hashing.WithStorageTimeoutAsync("hashing", path, _timeProvider, cancellationToken);
        return await hashing;
    }

    private async Task<Stream> OpenReadAsync(string path, CancellationToken cancellationToken)
        => await _client.OpenRead(path, cancellationToken)
           ?? throw new FileNotFoundException($"'{path}' is not in the storage.", path);

    private async Task<byte[]> ReadAsync(string path, CancellationToken cancellationToken)
        => await TryReadAsync(path, cancellationToken) ?? throw new FileNotFoundException($"'{path}' is not in the storage.", path);

    // Null for a file that does not exist, for which the client returns null although its signature does not say so.
    private async Task<byte[]?> TryReadAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = await _client.OpenRead(path, cancellationToken);
        if (stream is null)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken)
            .WithStorageTimeoutAsync("reading", path, _timeProvider, cancellationToken);
        return buffer.ToArray();
    }

    /// <summary>Decodes the content of a file as text, in the encoding its byte order mark names, else UTF-8.</summary>
    private static string DecodeText(byte[] content) => StorageText.Decode(content, out _, out _);

    private readonly record struct StorageListing(string Path, bool IsFolder, StorageVersion Version);

    private readonly record struct ConvertedContent(byte[] Content, string Text, string Hash, StorageVersion Version);
}
