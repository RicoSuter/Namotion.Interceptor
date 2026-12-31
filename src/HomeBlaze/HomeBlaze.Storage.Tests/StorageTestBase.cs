using System.Text;
using System.Text.Json;
using HomeBlaze.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Messaging;
using HomeBlaze.Services.Secrets;
using HomeBlaze.Storage.Abstractions;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Storage.Tests;

/// <summary>
/// A storage container on a temporary directory, wired with the application's interceptor context.
/// </summary>
/// <remarks>
/// One collection for all derived classes: the gates and counters of <see cref="GatedFile"/> and the callback
/// of <see cref="CallbackSubject"/> are static, so tests that use them must not run next to each other.
/// </remarks>
[Collection(nameof(StorageTestBase))]
public abstract class StorageTestBase : IAsyncLifetime
{
    protected static readonly TimeSpan WatcherTimeout = TimeSpan.FromSeconds(20);

    // Work that waits for something that never happens never completes, so the wait for it ends the test instead.
    protected static readonly TimeSpan DeadlockTimeout = TimeSpan.FromSeconds(30);

    private readonly List<FluentStorageContainer> _storages = [];
    private readonly List<DirectoryInfo> _temporaryDirectories = [];
    private ServiceProvider? _serviceProvider;

    protected StorageTestBase()
    {
        GatedFile.Reset();
        CallbackSubject.Reset();
    }

    protected DirectoryInfo StorageDirectory { get; } = Directory.CreateTempSubdirectory("homeblaze-storage-");

    /// <summary>The context of the storage connected last.</summary>
    protected IInterceptorSubjectContext? Context { get; private set; }

    /// <summary>The type provider of the storage created last.</summary>
    protected TypeProvider? TypeProvider { get; private set; }

    /// <summary>The members of the subjects of the graph of <see cref="Context"/> that <paramref name="predicate"/> selects.</summary>
    protected HashSet<RegisteredSubjectProperty> GetMembers(Func<RegisteredSubjectProperty, bool> predicate) =>
        [.. Context!.GetService<ISubjectRegistry>().KnownSubjects.Values.SelectMany(subject => subject.Properties).Where(predicate)];

    /// <summary>The subjects of type <typeparamref name="T"/> in the graph of <see cref="Context"/>.</summary>
    protected IInterceptorSubject[] GetSubjects<T>() =>
        [.. Context!.GetService<ISubjectRegistry>().KnownSubjects.Keys.Where(subject => subject is T)];

    /// <summary>The file of a secret store for the storage created next, or null for a storage without one.</summary>
    protected string? SecretsPath { get; set; }

    protected async Task<FluentStorageContainer> ConnectAsync(
        bool enableFileWatching = false,
        Action<FluentStorageContainer>? configure = null,
        bool withSampleTypes = true,
        Action<IServiceCollection>? configureServices = null)
    {
        var storage = CreateStorage(enableFileWatching, configure, withSampleTypes: withSampleTypes, configureServices: configureServices);
        await storage.ConnectAsync(CancellationToken.None);
        return storage;
    }

    /// <summary>
    /// The storage of <see cref="ConnectAsync"/> before it connects, for tests that start it another way.
    /// </summary>
    /// <param name="enableFileWatching">Whether the storage watches its directory.</param>
    /// <param name="configure">Configures the storage before it is returned.</param>
    /// <param name="logger">The logger of the storage.</param>
    /// <param name="withSampleTypes">Whether the types of the samples and of the tests are loaded, or only those of the storage.</param>
    /// <param name="configureServices">Adds services, such as loggers, before the service provider is built.</param>
    protected FluentStorageContainer CreateStorage(
        bool enableFileWatching = false,
        Action<FluentStorageContainer>? configure = null,
        ILogger<FluentStorageContainer>? logger = null,
        bool withSampleTypes = true,
        Action<IServiceCollection>? configureServices = null)
    {
        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(FluentStorageContainer).Assembly);
        if (withSampleTypes)
        {
            typeProvider.AddAssembly(typeof(Samples.Motor).Assembly);
            typeProvider.AddAssembly(typeof(GatedFile).Assembly);
        }

        var typeRegistry = new SubjectTypeRegistry(typeProvider);
        TypeProvider = typeProvider;

        // The application's context, so that the Children setters run change tracking, registry and lifecycle code.
        var services = new ServiceCollection();
        var context = SubjectContextFactory.Create(services);
        services.AddSingleton(typeProvider);
        services.AddSingleton(typeRegistry);
        services.AddSingleton(context);
        if (SecretsPath is { } secretsPath)
        {
            services.AddSingleton(new SecretStore(secretsPath));
        }

        services.AddSingleton<SubjectFactory>();
        services.AddSingleton<ConfigurableSubjectSerializer>();
        services.AddSingleton<EventBus>();
        services.AddSingleton<RootManager>();
        services.AddSingleton(sp => new SubjectPathResolver(context, () => sp.GetRequiredService<RootManager>().Root));
        services.AddSingleton<MarkdownContentParser>();
        configureServices?.Invoke(services);
        var serviceProvider = services.BuildServiceProvider();
        _serviceProvider = serviceProvider;
        Context = context;

        // As the root manager of the application does.
        context.AddService<ISubjectPathResolver>(serviceProvider.GetRequiredService<SubjectPathResolver>());

        var storage = new FluentStorageContainer(
            typeRegistry,
            serviceProvider.GetRequiredService<ConfigurableSubjectSerializer>(),
            serviceProvider,
            logger)
        {
            ConnectionString = StorageDirectory.FullName,
            EnableFileWatching = enableFileWatching
        };

        ((IInterceptorSubject)storage).Context.AddFallbackContext(context);
        configure?.Invoke(storage);
        _storages.Add(storage);
        return storage;
    }

    /// <summary>Connects a storage for which only the given types and those of the storage are loaded.</summary>
    protected Task<FluentStorageContainer> ConnectWithTypesAsync(params Type[] types) => ConnectWithTypesAsync(null, types);

    protected async Task<FluentStorageContainer> ConnectWithTypesAsync(ILogger<FluentStorageContainer>? logger, params Type[] types)
    {
        var storage = CreateStorage(logger: logger, withSampleTypes: false);
        TypeProvider!.AddTypes(types);
        await storage.ConnectAsync(CancellationToken.None);
        return storage;
    }

    protected Samples.Motor CreateMotor(string name = "Motor")
        => new(_serviceProvider!.GetRequiredService<IInterceptorSubjectContext>()) { Name = name };

    protected static string SerializeMotor(string name)
    {
        // Serialized with services of its own, so the subject is not part of the storage under test.
        var typeProvider = new TypeProvider();
        typeProvider.AddAssembly(typeof(Samples.Motor).Assembly);

        var services = new ServiceCollection();
        services.AddSingleton(typeProvider);
        services.AddSingleton(new SubjectTypeRegistry(typeProvider));
        services.AddSingleton<IInterceptorSubjectContext>(InterceptorSubjectContext.Create());
        services.AddSingleton<SubjectFactory>();
        services.AddSingleton<ConfigurableSubjectSerializer>();

        using var serviceProvider = services.BuildServiceProvider();
        var motor = new Samples.Motor(serviceProvider.GetRequiredService<IInterceptorSubjectContext>()) { Name = name };
        return serviceProvider.GetRequiredService<ConfigurableSubjectSerializer>().Serialize(motor);
    }

    /// <summary>The JSON file of a storage that is nested in another one and follows nothing by itself.</summary>
    protected static string SerializeStorage(string directory, string? containerName = null)
        => $$"""
            {
              "$type": "{{typeof(FluentStorageContainer).FullName}}",
              "storageType": "disk",
              "connectionString": {{JsonSerializer.Serialize(directory)}},
              "containerName": {{JsonSerializer.Serialize(containerName)}},
              "enableFileWatching": false,
              "reconcileIntervalSeconds": 0
            }
            """;

    protected string GetFullPath(string relativePath)
        => Path.Combine(StorageDirectory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Reads a metadata file of the storage directory, failing the test when it cannot be read.</summary>
    private protected StorageMetadataFile ReadMetadataFile(string relativePath)
        => StorageMetadataFile.TryParse(File.ReadAllBytes(GetFullPath(relativePath)), out var file, out var error)
            ? file
            : throw error;

    protected JsonElement ReadJson(string relativePath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(GetFullPath(relativePath)));
        return document.RootElement.Clone();
    }

    protected void WriteFile(string relativePath, string content = "content")
    {
        var fullPath = GetFullPath(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    /// <summary>
    /// Replaces the content of a file with content of the same length and keeps its modification time, so that
    /// a listing shows no change.
    /// </summary>
    protected void ChangeContentOnly(string relativePath, string content)
    {
        var modified = File.GetLastWriteTimeUtc(GetFullPath(relativePath));
        WriteFile(relativePath, content);
        File.SetLastWriteTimeUtc(GetFullPath(relativePath), modified);
    }

    protected static async Task WriteBlobAsync(
        IStorageContainer storage, string path, string content, CancellationToken cancellationToken = default)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        await storage.WriteBlobAsync(path, stream, cancellationToken);
    }

    /// <summary>A directory next to <see cref="StorageDirectory"/>, deleted with the test.</summary>
    protected DirectoryInfo CreateTemporaryDirectory()
    {
        var directory = Directory.CreateTempSubdirectory("homeblaze-storage-");
        _temporaryDirectories.Add(directory);
        return directory;
    }

    /// <summary>
    /// Waits for something that passes started by the trigger bring about, with a clock that only the test moves.
    /// </summary>
    private protected static Task WaitWhileClockRunsAsync(ManualTimeProvider timeProvider, Func<bool> condition)
        => AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                // A quiet period per poll: a storage call is given up after thirty of them, which no call on a local disk takes.
                timeProvider.Advance(ReconcileTrigger.QuietPeriod);
                return condition();
            },
            WatcherTimeout);

    protected static IReadOnlySet<string> Named(params string[] relativePaths)
        => relativePaths.ToHashSet(StringComparer.Ordinal);

    protected DetachCounter CountDetachesOf(IInterceptorSubject subject)
    {
        var counter = new DetachCounter(subject);
        Context!.AddService<ILifecycleHandler>(counter);
        return counter;
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public virtual async Task DisposeAsync()
    {
        try
        {
            await StorageCleanup.DisposeAsync(_storages);
        }
        finally
        {
            _serviceProvider?.Dispose();
        }

        await StorageCleanup.DeleteAsync(StorageDirectory);
        foreach (var directory in _temporaryDirectories)
        {
            await StorageCleanup.DeleteAsync(directory);
        }
    }

    protected sealed class DetachCounter(IInterceptorSubject subject) : ILifecycleHandler
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
            if (change.IsContextDetach && ReferenceEquals(change.Subject, subject))
            {
                Interlocked.Increment(ref _count);
            }
        }
    }
}
