using System.Reflection;
using System.Text.Json;
using HomeBlaze.Services;
using HomeBlaze.Storage.Abstractions;
using HomeBlaze.Storage.Files;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Storage.Internal;

/// <summary>
/// Creates the subjects of the files of a storage.
/// </summary>
internal sealed class FileSubjectFactory
{
    // The $type of Files/Plugins.json in installations that are older than the plugin providers.
    private const string RemovedPluginManagerTypeName = "HomeBlaze.Plugins.PluginManager";

    private const string RemovedPluginManagerReason =
        "This type was replaced by HomeBlaze.Plugins.NuGetPluginProvider. Edit this file: change its \"$type\" to that name and " +
        "remove \"cacheDirectory\": \"PluginsCache\", and check that \"feeds\" lists its feeds. Its plugins load once it is saved.";

    private readonly SubjectTypeRegistry _typeRegistry;
    private readonly ConfigurableSubjectSerializer _serializer;
    private readonly TypeProvider _typeProvider;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger? _logger;

    public FileSubjectFactory(
        SubjectTypeRegistry typeRegistry,
        ConfigurableSubjectSerializer serializer,
        IServiceProvider serviceProvider,
        ILogger? logger = null)
    {
        _typeRegistry = typeRegistry;
        _serializer = serializer;
        _typeProvider = serviceProvider.GetRequiredService<TypeProvider>();
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    /// <summary>
    /// Creates the subject of a file from the type that is registered for its extension, or a
    /// <see cref="GenericFile"/> when none is. The subject is not loaded. A JSON file is created from its text
    /// with <see cref="CreateFromJson"/> instead.
    /// </summary>
    /// <remarks>
    /// The constructor of a registered type takes the storage and the path, and after them services.
    /// </remarks>
    public IInterceptorSubject CreateFile(IStorageContainer storage, string path)
    {
        // Without the flow of the caller, as for a subject from JSON: the constructor is code of the file type.
        using var suppressedFlow = ExecutionContext.SuppressFlow();

        var mappedType = _typeRegistry.ResolveTypeForExtension(Path.GetExtension(path));
        return mappedType != null
            ? (IInterceptorSubject)ActivatorUtilities.CreateInstance(_serviceProvider, mappedType, storage, path)
            : new GenericFile(storage, path);
    }

    /// <summary>Gets whether a type is registered for the extension of the path, so that <see cref="CreateFile"/> gives no <see cref="GenericFile"/>.</summary>
    public bool HasFileType(string path) => _typeRegistry.ResolveTypeForExtension(Path.GetExtension(path)) != null;

    /// <summary>Gets whether a type with the full name is loaded.</summary>
    public bool IsTypeLoaded(string typeName) => _typeProvider.TryGetType(typeName, out _);

    /// <summary>
    /// Creates the subject of a JSON file from its text: the configurable subject it describes, a <see cref="JsonFile"/>
    /// when the text is plain JSON or invalid JSON without a <c>$type</c>, or an <see cref="UnknownSubject"/> when its
    /// <c>$type</c> cannot be created or the text is invalid JSON with a <c>$type</c>. Logs the values that cannot be
    /// read, see <see cref="LogSkippedProperties"/>, and returns them in <paramref name="skipped"/>.
    /// </summary>
    public IInterceptorSubject CreateFromJson(
        IStorageContainer storage, string path, string json, out IReadOnlyCollection<SkippedConfigurationProperty> skipped)
    {
        // A configurable subject enters the context when it is created, which runs lifecycle handlers as an
        // assignment to the tree does. With the flow of the caller, work that a handler starts would count as
        // part of the work item that creates the subject, and its calls into the storage would be refused.
        using var suppressedFlow = ExecutionContext.SuppressFlow();

        skipped = [];
        IInterceptorSubject? created = null;
        Exception? creationException = null;
        var skippedProperties = new List<SkippedConfigurationProperty>();
        try
        {
            // Every configurable type is a subject as well.
            if (_serializer.Deserialize(json, instance => created = instance, skippedProperties.Add) is IInterceptorSubject subject)
            {
                LogSkippedProperties(storage, path, skippedProperties);
                skipped = skippedProperties;
                return subject;
            }
        }
        catch (Exception) when (created is not null && skippedProperties.Count > 0)
        {
            // Only values were rejected and all others are set, so the subject exists without them, as one that was
            // running when its file was edited does.
            LogSkippedProperties(storage, path, skippedProperties);
            skipped = skippedProperties;
            return created;
        }
        catch (Exception exception)
        {
            // Classified below, once the text is known to be valid JSON with a type.
            creationException = exception;
            Release(created);
        }

        // Read again only for a file that gives no subject, so the file of a subject is parsed once.
        string? typeName;
        try
        {
            typeName = ReadTypeName(json);
        }
        catch (JsonException exception)
        {
            // A file with a $type marker is a subject file whose content is corrupt, not plain data, so it stays
            // visible as a placeholder instead of becoming a plain file. Expected for a file that is still being written.
            if (!json.Contains("\"$type\"", StringComparison.Ordinal))
            {
                _logger?.LogDebug(exception, "Not valid JSON, read as a plain file: {Path}", path);
                return new JsonFile(storage, path);
            }

            // Not a warning: the placeholder shows the error, and a file that is still being written would warn on every save.
            _logger?.LogDebug(exception, "Invalid JSON with a $type marker in: {Path}", path);
            return new UnknownSubject(storage, path, string.Empty, FormatInvalidJson(exception));
        }

        if (typeName is null)
        {
            return new JsonFile(storage, path);
        }

        string reason;
        if (creationException is not null)
        {
            _logger?.LogError(creationException, "Failed to create subject of type {Type} from: {Path}", typeName, path);

            // The message of the constructor rather than an inner cause: only the wrapper of reflection is unwrapped.
            reason = creationException is TargetInvocationException { InnerException: { } inner } ? inner.Message : creationException.Message;
        }
        else
        {
            reason = typeName == RemovedPluginManagerTypeName
                ? RemovedPluginManagerReason
                : _typeProvider.TryGetType(typeName, out _)
                ? UnknownSubject.TypeNotConfigurableReason
                : UnknownSubject.TypeNotLoadedReason;
        }

        return new UnknownSubject(storage, path, typeName, reason);
    }

    // The reader counts lines from zero and ends its message with that position, while an editor counts from one.
    private static string FormatInvalidJson(JsonException exception)
    {
        var positionStart = exception.Message.IndexOf(" LineNumber: ", StringComparison.Ordinal);
        var message = positionStart < 0 ? exception.Message : exception.Message[..positionStart];
        return $"Invalid JSON on line {exception.LineNumber + 1}: {message}";
    }

    /// <summary>Reads the <c>$type</c> of a JSON object, or null when the text is no object or has no such string.</summary>
    /// <exception cref="JsonException">The text is not valid JSON.</exception>
    private static string? ReadTypeName(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty(ConfigurableSubjectSerializer.TypeDiscriminatorPropertyName, out var typeElement) ||
            typeElement.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var typeName = typeElement.GetString();
        return string.IsNullOrWhiteSpace(typeName) ? null : typeName;
    }

    /// <summary>
    /// Logs as a warning the properties that were skipped when the configuration of the file at the path was read. One that
    /// was skipped for a type that is not loaded is logged as information until startup has completed, because a plugin
    /// may still add the type; the storage warns then about those that remain.
    /// </summary>
    public void LogSkippedProperties(
        IStorageContainer storage, string path, IReadOnlyCollection<SkippedConfigurationProperty> skipped)
    {
        if (skipped.Count == 0)
        {
            return;
        }

        var unreadable = skipped.Where(property => property.UnknownTypeNames.Count == 0).ToList();
        if (unreadable.Count > 0)
        {
            _logger?.LogWarning(
                "The configuration of {Path} has values that could not be applied. Each stays in the file until its property is changed; correct them in the file: {Issues}",
                path, ConfigurableSubjectSerializer.DescribeSkippedProperties(unreadable));
        }

        var isStartupCompleted = storage is not IInterceptorSubject subject || subject.Context.IsStartupCompleted();
        foreach (var property in skipped.Except(unreadable))
        {
            _logger?.Log(
                isStartupCompleted ? LogLevel.Warning : LogLevel.Information,
                "The value of {Property} in {Path} needs the types {Types}, which are not loaded. It stays in the file and is applied once they are loaded.",
                property.PropertyName, path, string.Join(", ", property.UnknownTypeNames));
        }
    }

    /// <summary>
    /// Takes a subject that entered the context when it was created and that no property holds out of that
    /// context, which detaches it as leaving the tree would have: a hosted service is stopped. The same for
    /// the subjects that are embedded in a page which is not in the tree. Does nothing for any other subject.
    /// </summary>
    public void Release(IInterceptorSubject? subject)
    {
        if (subject is null)
        {
            return;
        }

        // Without the flow of the caller, as for a subject from JSON: detaching runs lifecycle handlers too.
        using var suppressedFlow = ExecutionContext.SuppressFlow();

        // A page enters the context only with the tree, but the subjects embedded in it when they are created.
        // A page in the tree holds them in a property, so they are left alone here.
        if (subject is MarkdownFile page)
        {
            foreach (var embedded in page.Children.Values)
            {
                ReleaseUnreferenced(embedded);
            }
        }

        ReleaseUnreferenced(subject);
    }

    private void ReleaseUnreferenced(IInterceptorSubject subject)
    {
        // A subject that a property holds leaves the context with the assignment that removes it from there.
        // Both answers are acted on after the lock of the lifecycle is released, which TryRunWhileAttached
        // warns against. Its callback cannot do it either, because that must not change the graph. It is
        // safe only because nothing but the worker of the storage has a subject that is not placed.
        if (subject.GetReferenceCount() == 0 &&
            _serviceProvider.GetService<IInterceptorSubjectContext>() is { } context &&
            context.TryGetLifecycleInterceptor() is { } lifecycle &&
            lifecycle.TryRunWhileAttached(subject, static () => { }))
        {
            _serializer.ReleaseSecrets(subject);
            subject.Context.RemoveFallbackContext(context);
        }
    }

    /// <summary>
    /// Checks whether the JSON text describes a subject of the type of the given one, which can then take the
    /// text as its configuration instead of being replaced.
    /// </summary>
    /// <exception cref="JsonException">The text is not valid JSON.</exception>
    public static bool DescribesTypeOf(IInterceptorSubject subject, string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.ValueKind == JsonValueKind.Object &&
               document.RootElement.TryGetProperty(ConfigurableSubjectSerializer.TypeDiscriminatorPropertyName, out var typeName) &&
               typeName.ValueKind == JsonValueKind.String &&
               typeName.ValueEquals(subject.GetType().FullName);
    }
}
