using System.Text;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Services.DataDirectories;
using HomeBlaze.Services.Messaging;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;

namespace HomeBlaze.Services;

/// <summary>
/// Manages loading and access to the root subject.
/// Bootstraps the system from the root configuration file and provides the instance data directory.
/// </summary>
public class RootManager : BackgroundService, IHostedLifecycleService, IConfigurationWriter, IDataDirectoryProvider
{
    private readonly SubjectTypeRegistry _typeRegistry;
    private readonly ConfigurableSubjectSerializer _serializer;
    private readonly IInterceptorSubjectContext _context;
    private readonly ILogger<RootManager>? _logger;
    private readonly SubjectDataDirectories _dataDirectories;

    // Continuations run off the loading thread so a UI waiter cannot resume inline inside the load.
    private readonly TaskCompletionSource<IInterceptorSubject> _rootLoaded = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Serializes the writes of the root configuration file. Two at once would both open the file, and the one that
    // serialized the earlier state could write last.
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>
    /// The root subject loaded from configuration.
    /// </summary>
    public IInterceptorSubject? Root { get; internal set; }

    /// <summary>
    /// Whether the root has been loaded. This turns true before the root's context is wired, so it
    /// is a state probe rather than a gate. Wait on <see cref="RootLoaded"/> to use the graph.
    /// </summary>
    public bool IsLoaded => Root != null;

    /// <summary>
    /// Full path of the root configuration file.
    /// </summary>
    public string ConfigurationPath { get; }

    /// <inheritdoc />
    public string DataDirectory { get; }

    public RootManager(
        SubjectTypeRegistry typeRegistry,
        ConfigurableSubjectSerializer serializer,
        IInterceptorSubjectContext context,
        SubjectPathResolver pathResolver,
        EventBus eventBus,
        IConfiguration? configuration = null,
        ILogger<RootManager>? logger = null,
        ILoggerFactory? loggerFactory = null)
    {
        _typeRegistry = typeRegistry;
        _serializer = serializer;
        _context = context;
        _logger = logger;

        ConfigurationPath = HomeBlazePaths.GetRootConfigurationPath(configuration);
        DataDirectory = Path.GetDirectoryName(ConfigurationPath)!;

        // Register self with context for subjects to access, which also serves IDataDirectoryProvider
        // lookups: storage, history and connectors resolve their relative paths against it.
        context.AddService(this);

        _dataDirectories = new SubjectDataDirectories(
            DataDirectory,
            cancellationToken => GraphSettling.WaitAsync(this, () => _dataDirectories!.StorageLeftGraph, cancellationToken),
            subject => this.GetConfigurationWriter(subject),
            InterceptorHostingExtensions.WaitForHostedServicesStoppedAsync,
            TimeProvider.System,
            loggerFactory?.CreateLogger<SubjectDataDirectories>() ?? NullLogger<SubjectDataDirectories>.Instance,
            () => GraphSettling.DescribePendingLoads(this));
        context.AddService(_dataDirectories);

        // Subjects loaded below resolve their own canonical path (the history stores do it on every
        // recorded change), so the resolver has to be in the context before the graph exists. Taking
        // it as a dependency is what guarantees that ordering.
        context.AddService<ISubjectPathResolver>(pathResolver);

        // The bus subscribes to a subject when it attaches, so it has to be in the context before the graph is built
        // for the subjects loaded at startup to be subscribed.
        context.AddService<IEventBus>(eventBus);

        // Make host logging available to context services and lifecycle handlers, which are
        // constructed by the context factory before any provider exists and so cannot inject it
        // (for example PropertyAttributeInitializer warning on a [State]/secret conflict). Runs
        // before the root graph is built in ExecuteAsync, so handlers see it during attach.
        if (loggerFactory is not null)
        {
            context.AddService(loggerFactory);
        }
    }

    /// <summary>
    /// Completes with the root subject once the background load has attached its context, and faults
    /// with the load exception so waiters do not hang on a root that will never appear.
    /// Assigning <see cref="Root"/> directly does not complete it.
    /// </summary>
    public Task<IInterceptorSubject> RootLoaded => _rootLoaded.Task;

    /// <inheritdoc />
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Cancels the data folder requests that still wait. Called by the host once every hosted service has stopped, so that
    /// a subject still gets its folder in its own stop and sees its own stopping token canceled before its request.
    /// </summary>
    public Task StoppedAsync(CancellationToken cancellationToken)
    {
        _dataDirectories.Stop();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        // Also for a host that disposes the manager without calling StoppedAsync.
        _dataDirectories.Stop();
        base.Dispose();
        GC.SuppressFinalize(this);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _dataDirectories.StartSettling();
        try
        {
            _rootLoaded.TrySetResult(await LoadAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Cancelled rather than faulted, so a waiting UI treats a normal shutdown as one.
            _rootLoaded.TrySetCanceled(stoppingToken);
            throw;
        }
        catch (Exception exception)
        {
            _rootLoaded.TrySetException(exception);
            throw;
        }
    }

    private async Task<IInterceptorSubject> LoadAsync(CancellationToken cancellationToken)
    {
        if (Root != null)
        {
            return Root;
        }

        _logger?.LogInformation("Loading root configuration from: {Path}", ConfigurationPath);

        if (!File.Exists(ConfigurationPath))
        {
            throw new FileNotFoundException($"Root configuration file not found: {ConfigurationPath}", ConfigurationPath);
        }

        var content = await File.ReadAllBytesAsync(ConfigurationPath, cancellationToken);
        var json = DecodeText(content, out var isExact);
        if (isExact)
        {
            json = await ConvertSecretsAsync(json, cancellationToken);
        }
        else
        {
            _logger?.LogWarning(
                "The root configuration {Path} is not valid text in its encoding, so its plaintext secrets are not moved to the secret store; save it as UTF-8 to move them.",
                ConfigurationPath);
        }

        using var startup = _context.DeferHostedServiceStarts();
        var skipped = new List<SkippedConfigurationProperty>();

        // All IConfigurable implementations are also IInterceptorSubject (via [InterceptorSubject] attribute)
        Root = _serializer.Deserialize(json, created: null, skipped.Add) as IInterceptorSubject ??
            throw new InvalidOperationException("Failed to deserialize root configuration");
        if (skipped.Count > 0)
        {
            _logger?.LogWarning(
                "The root configuration has issues that saving it would lose; correct them in the file and restart HomeBlaze: {Issues}",
                ConfigurableSubjectSerializer.DescribeSkippedProperties(skipped));
        }

        Root.Context.AddFallbackContext(_context);

        _logger?.LogInformation("Root loaded: {Type}", Root.GetType().FullName);
        _context.AddService(Root);

        // Publish readiness before deferral disposal releases deferred starts.
        _rootLoaded.TrySetResult(Root);

        return Root;
    }

    // Decodes in the encoding the byte order mark names, else UTF-8. Not exact when a byte is not valid in that encoding and
    // became U+FFFD: writing the text back would replace such bytes for good, such as an umlaut in a file saved as Windows-1252.
    private static string DecodeText(byte[] content, out bool isExact)
    {
        using var reader = new StreamReader(new MemoryStream(content), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        if (!text.Contains('�'))
        {
            isExact = true;
            return text;
        }

        var encoding = reader.CurrentEncoding;
        var preamble = content.AsSpan().StartsWith(encoding.Preamble) ? encoding.Preamble : [];
        isExact = content.AsSpan().SequenceEqual([.. preamble, .. encoding.GetBytes(text)]);
        return text;
    }

    // Root.json is outside the storage, so its plaintext secrets are moved here. The target of a symbolic link is replaced,
    // so the link stays. A failure, such as for a file mounted on its own, which cannot be replaced, leaves the file as it is.
    private async Task<string> ConvertSecretsAsync(string json, CancellationToken cancellationToken)
    {
        try
        {
            if (!_serializer.TryConvertSecrets(json, ConfigurationNaming.JsonProperty, out var converted))
            {
                return json;
            }

            var targetPath = new FileInfo(ConfigurationPath).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? ConfigurationPath;
            await AtomicFile.WriteAllTextAsync(targetPath, converted, cancellationToken);
            _logger?.LogInformation("Moved the plaintext secrets of the root configuration to the secret store.");
            return converted;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger?.LogWarning(exception, "The plaintext secrets of the root configuration could not be moved to the secret store and stay in {Path}.", ConfigurationPath);
            return json;
        }
    }

    /// <summary>
    /// Writes the root configuration to disk when the subject is the root or nested in its configuration.
    /// Writes run one after the other.
    /// </summary>
    public async Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        var root = Root;
        if (root == null || subject.TryGetConfigurationOwner(candidate => ReferenceEquals(candidate, root)) == null)
            return false;

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            _logger?.LogInformation("Saving root configuration to: {Path}", ConfigurationPath);

            var json = _serializer.Serialize(root);
            await File.WriteAllTextAsync(ConfigurationPath, json, cancellationToken);

            _logger?.LogInformation("Root configuration saved successfully");
        }
        finally
        {
            _writeLock.Release();
        }

        return true;
    }
}
