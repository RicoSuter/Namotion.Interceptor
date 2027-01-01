using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Services.Secrets;
using HomeBlaze.Services.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services;

/// <summary>
/// Serializes and deserializes IConfigurable instances to/from JSON.
/// Uses "$type" discriminator for polymorphic serialization via System.Text.Json.
/// Only serializes properties marked with [Configuration].
/// Uses ActivatorUtilities for DI-aware construction during deserialization.
/// </summary>
/// <remarks>
/// Every method that reads or writes JSON takes a <see cref="ConfigurationNaming"/>. It defaults to
/// <see cref="ConfigurationNaming.JsonProperty"/>, the naming of configuration files.
/// </remarks>
public class ConfigurableSubjectSerializer
{
    /// <summary>
    /// Name of the JSON property that holds the full type name of a serialized subject.
    /// </summary>
    public const string TypeDiscriminatorPropertyName = "$type";

    private static readonly JsonSerializerOptions IndentedOptions = new() { WriteIndented = true };
    private static readonly JsonDocumentOptions NoDuplicatePropertiesOptions = new() { AllowDuplicateProperties = false };

    private readonly TypeProvider _typeProvider;
    private readonly IServiceProvider _serviceProvider;

    private OptionsSnapshot? _optionsSnapshot;

    // Null without a SecretStore service, which leaves secret values as they are.
    private readonly SecretReferences? _secrets;

    // Null without a SecretStore service, which leaves configuration text as it is.
    private readonly SecretConverter? _secretConverter;

    // Never cleared: holds its Type keys, and with them their assemblies, as long as the serializer lives, like TypeProvider.
    private readonly ConcurrentDictionary<(Type Type, ConfigurationNaming Naming), JsonElement?> _defaultConfigurations = new();

    public ConfigurableSubjectSerializer(TypeProvider typeProvider, IServiceProvider serviceProvider)
    {
        _typeProvider = typeProvider;
        _serviceProvider = serviceProvider;

        // One instance for both namings, so a key read with one naming is kept when written with the other.
        var store = serviceProvider.GetService<SecretStore>();
        _secrets = store is not null
            ? new SecretReferences(store, serviceProvider.GetService<ILogger<ConfigurableSubjectSerializer>>())
            : null;
        _secretConverter = store is not null ? new SecretConverter(store) : null;
    }

    // New instances, resolvers included: System.Text.Json shares cached metadata across options instances that have
    // equal settings and the same resolver instance, so reusing a resolver would keep serving the old $type list.
    private OptionsSnapshot Options
    {
        get
        {
            var types = _typeProvider.Types;
            var snapshot = Volatile.Read(ref _optionsSnapshot);
            if (snapshot is null || !ReferenceEquals(snapshot.Types, types))
            {
                var jsonPropertyOptions = CreateOptions(ConfigurationNaming.JsonProperty, _secrets);
                var cSharpPropertyOptions = CreateOptions(ConfigurationNaming.CSharpProperty, _secrets);
                snapshot = new OptionsSnapshot(
                    types,
                    jsonPropertyOptions,
                    cSharpPropertyOptions,
                    _secrets is null ? jsonPropertyOptions : CreateOptions(ConfigurationNaming.JsonProperty, secrets: null),
                    _secrets is null ? cSharpPropertyOptions : CreateOptions(ConfigurationNaming.CSharpProperty, secrets: null));
                Volatile.Write(ref _optionsSnapshot, snapshot);
            }

            return snapshot;
        }
    }

    private JsonSerializerOptions CreateOptions(ConfigurationNaming naming, SecretReferences? secrets) =>
        new()
        {
            TypeInfoResolver = new ConfigurationJsonTypeInfoResolver(_typeProvider, _serviceProvider, naming) { Secrets = secrets },
            PropertyNamingPolicy = naming == ConfigurationNaming.JsonProperty ? JsonNamingPolicy.CamelCase : null,
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter() }
        };

    private static IConfigurable GetConfigurable(IInterceptorSubject subject)
    {
        return subject as IConfigurable ?? throw new ArgumentException(
            $"Subject must implement IConfigurable. Type: {subject.GetType().FullName}",
            nameof(subject));
    }

    // The configuration properties of the subject itself are matched by this name and not by the options.
    internal static string GetJsonName(string propertyName, ConfigurationNaming naming) =>
        naming == ConfigurationNaming.JsonProperty ? JsonNamingPolicy.CamelCase.ConvertName(propertyName) : propertyName;

    /// <summary>
    /// Serializes an IConfigurable to JSON with $type discriminator.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The type of the subject, or of a value in its configuration, has a secret configuration property that is not a string property of a subject.
    /// </exception>
    /// <exception cref="IOException">The secret store cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The secret store cannot be written.</exception>
    /// <remarks>
    /// A secret value is written as a reference to the <see cref="SecretStore"/>, and a changed one is stored when it is
    /// serialized, before the file that references it is written. A write of the result that is refused or fails leaves
    /// the changed secret in effect, under the key the file references already.
    /// </remarks>
    public string Serialize(IInterceptorSubject subject, ConfigurationNaming naming = ConfigurationNaming.JsonProperty)
    {
        return JsonSerializer.Serialize(GetConfigurable(subject), typeof(IConfigurable), Options.Get(naming));
    }

    /// <summary>
    /// Serializes like <see cref="Serialize(IInterceptorSubject, ConfigurationNaming)"/>, without the configuration
    /// properties of the subject itself for which <paramref name="isExcluded"/> returns true.
    /// </summary>
    /// <param name="subject">The subject to serialize. It must be registered.</param>
    /// <param name="isExcluded">Receives a registered property of the subject and returns true to leave it out.</param>
    /// <param name="naming">The naming of the JSON.</param>
    /// <exception cref="InvalidOperationException">
    /// The subject is not registered, or its type, or that of a value in its configuration, has a secret configuration property that is not a string property of a subject.
    /// </exception>
    /// <exception cref="IOException">The secret store cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The secret store cannot be written.</exception>
    /// <remarks>
    /// The value of an excluded property is not read. A subject that is nested in another property is written
    /// in full, also when it has a property that would be excluded. Secret values are stored as by
    /// <see cref="Serialize(IInterceptorSubject, ConfigurationNaming)"/>.
    /// </remarks>
    public string Serialize(
        IInterceptorSubject subject,
        Func<RegisteredSubjectProperty, bool> isExcluded,
        ConfigurationNaming naming = ConfigurationNaming.JsonProperty)
    {
        _ = GetConfigurable(subject);

        var options = Options.Get(naming);
        var type = subject.GetType();
        var registeredSubject = subject.TryGetRegisteredSubject() ?? throw new InvalidOperationException(
            $"Subject must be registered to exclude its properties. Type: {type.FullName}");
        var result = new JsonObject { [TypeDiscriminatorPropertyName] = type.FullName };

        // The properties, their names, their filter and the callback of the type are those of the serializer, so that
        // the result equals Serialize apart from what is excluded.
        var typeInfo = options.GetTypeInfo(type);
        typeInfo.OnSerializing?.Invoke(subject);
        foreach (var property in typeInfo.Properties)
        {
            // The resolver creates every property from a member of the type and adds none of its own. A property
            // without a registered counterpart is skipped, as the filter of the serializer skips it.
            var declaredName = ((MemberInfo)property.AttributeProvider!).Name;
            if (property.Get is not { } getValue ||
                registeredSubject.TryGetProperty(declaredName) is not { } registeredProperty ||
                isExcluded(registeredProperty))
            {
                continue;
            }

            var value = getValue(subject);
            if (property.ShouldSerialize is { } shouldSerialize && !shouldSerialize(subject, value))
            {
                continue;
            }

            result[property.Name] = JsonSerializer.SerializeToNode(value, property.PropertyType, options);
        }

        return result.ToJsonString(options);
    }

    /// <summary>
    /// Serializes like <see cref="Serialize(IInterceptorSubject, ConfigurationNaming)"/> for the file whose values in
    /// <paramref name="skipped"/> the subject did not take. Each of them is written as it was read while its property is
    /// unchanged, so that the save does not lose it.
    /// </summary>
    /// <param name="subject">The subject to serialize. It must be registered when a value is kept.</param>
    /// <param name="skipped">The properties that were skipped when the file was read.</param>
    /// <param name="kept">Those of them that are still skipped once the result is written: the others hold a new value.</param>
    /// <param name="naming">The naming of the JSON.</param>
    /// <exception cref="InvalidOperationException">
    /// A property was changed whose value needs types that are not loaded or could not be created, so the JSON can hold
    /// only one of the two values, or see <see cref="Serialize(IInterceptorSubject, ConfigurationNaming)"/>.
    /// </exception>
    /// <exception cref="IOException">The secret store cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The secret store cannot be written.</exception>
    public string Serialize(
        IInterceptorSubject subject,
        IReadOnlyCollection<SkippedConfigurationProperty> skipped,
        out IReadOnlyCollection<SkippedConfigurationProperty> kept,
        ConfigurationNaming naming = ConfigurationNaming.JsonProperty)
    {
        kept = skipped;
        if (skipped.Count == 0)
        {
            return Serialize(subject, naming);
        }

        var changed = GetChanged(subject, skipped, naming);

        // Nothing is wrong with these values, they may still be applied later. Any other one is corrected by the change.
        if (changed.FirstOrDefault(property => property.UnknownTypeNames.Count > 0 || property.IsCreationFailed) is { } conflict)
        {
            var name = GetJsonName(conflict.PropertyName, naming);
            var (reason, remedy) = conflict.UnknownTypeNames.Count > 0
                ? ($"needs types which are not available ({string.Join(", ", conflict.UnknownTypeNames)})", "make sure that the plugins of the types have loaded")
                : ($"could not be created ({conflict.Exception.Message})", "remove the cause and restart HomeBlaze");
            throw new InvalidOperationException(
                $"Nothing was saved: '{name}' was changed, but the file has a value for it that {reason}, and saving would lose that value. " +
                $"Undo the change of '{name}', change the file itself, or {remedy}: the value of the file then replaces your change.");
        }

        kept = [.. skipped.Except(changed)];
        if (kept.Count == 0)
        {
            return Serialize(subject, naming);
        }

        // Excluded rather than replaced: writing the value of a secret property would store it under the key of the kept one.
        var keptNames = kept.Select(property => property.PropertyName).ToHashSet();
        var json = Serialize(subject, property => keptNames.Contains(property.Name), naming);

        // Appended as text, because a JsonNode cannot write every string that was read. The object has a $type at least.
        var members = kept.Select(property => $",{Environment.NewLine}  {JsonSerializer.Serialize(GetJsonName(property.PropertyName, naming))}: {property.Json}");
        return $"{json[..json.LastIndexOf('}')].TrimEnd()}{string.Concat(members)}{Environment.NewLine}}}";
    }

    private SkippedConfigurationProperty[] GetChanged(
        IInterceptorSubject subject, IReadOnlyCollection<SkippedConfigurationProperty> skipped, ConfigurationNaming naming) =>
        [.. skipped.Where(property => property.CurrentJson != SerializeCurrent(subject, property.PropertyName, property.PropertyType, naming))];

    // The options without secrets, so that comparing a value stores no secret of it.
    private string SerializeCurrent(IInterceptorSubject subject, string propertyName, Type propertyType, ConfigurationNaming naming) =>
        JsonSerializer.Serialize(subject.Properties[propertyName].GetValue?.Invoke(subject), propertyType, Options.GetDefault(naming));

    /// <summary>
    /// Gets whether the types that are loaded now can make a difference for a skipped property: all types that its value
    /// needs are loaded, and it was skipped for a missing type or a constructor that threw.
    /// </summary>
    public bool CanApplySkipped(SkippedConfigurationProperty property, ConfigurationNaming naming = ConfigurationNaming.JsonProperty) =>
        property.UnknownTypeNames.Count > 0
            ? UnknownTypeNames.Find(property.Json, property.PropertyType, Options.Get(naming)).Count == 0
            : property.IsCreationFailed;

    /// <summary>
    /// Sets the skipped properties whose values can be applied now, see <see cref="CanApplySkipped"/>, also when they were
    /// changed meanwhile, and no other property.
    /// </summary>
    /// <param name="subject">The subject that skipped the properties.</param>
    /// <param name="json">The configuration that the values are in.</param>
    /// <param name="skipped">The properties that were skipped.</param>
    /// <param name="naming">The naming of the JSON.</param>
    /// <returns>The properties that are still skipped.</returns>
    public IReadOnlyCollection<SkippedConfigurationProperty> ApplySkipped(
        IInterceptorSubject subject,
        string json,
        IReadOnlyCollection<SkippedConfigurationProperty> skipped,
        ConfigurationNaming naming = ConfigurationNaming.JsonProperty)
    {
        var applicable = skipped
            .Where(property => CanApplySkipped(property, naming))
            .Select(property => property.PropertyName)
            .ToHashSet();

        var remaining = skipped.Where(property => !applicable.Contains(property.PropertyName)).ToList();
        using var document = JsonDocument.Parse(json);

        // A failure is that of a property that is still skipped, which has the exception.
        _ = SetConfigurationProperties(
            subject, GetProperties(subject).Where(property => applicable.Contains(property.Name)), document.RootElement, defaults: null, skipped, remaining.Add, naming);
        return remaining;
    }

    /// <summary>
    /// Gets the configuration of a new subject of <paramref name="type"/> as
    /// <see cref="Serialize(IInterceptorSubject, ConfigurationNaming)"/> writes it, apart from a secret, which holds its
    /// value and not a reference: the values that <see cref="Deserialize(string, ConfigurationNaming)"/> gives a property
    /// that the JSON does not have.
    /// Null when <see cref="Deserialize(string, ConfigurationNaming)"/> does not create the type, or when creating or
    /// serializing the subject throws, which is logged.
    /// </summary>
    /// <remarks>
    /// Creates a subject of the type and releases it before a hosted service of it starts. Calls that race on the
    /// first request for a type can each create one. The result is cached, except null for a type that is not known
    /// yet, because a plugin can add it later.
    /// </remarks>
    public JsonElement? GetDefaultConfiguration(Type type, ConfigurationNaming naming = ConfigurationNaming.JsonProperty)
    {
        var key = (type, naming);
        if (_defaultConfigurations.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var defaults = CreateDefaultConfiguration(type, naming, out var isKnownType);
        return isKnownType ? _defaultConfigurations.GetOrAdd(key, defaults) : null;
    }

    private JsonElement? CreateDefaultConfiguration(Type type, ConfigurationNaming naming, out bool isKnownType)
    {
        isKnownType = type.FullName is { } fullName && _typeProvider.TryGetType(fullName, out var registeredType) && registeredType == type;
        if (!isKnownType)
        {
            return null;
        }

        // Work that a lifecycle handler starts for the subject does not carry the flow of the caller, and
        // the subject is released before the deferral ends, so its hosted services never start.
        using var suppressedFlow = ExecutionContext.IsFlowSuppressed() ? (AsyncFlowControl?)null : ExecutionContext.SuppressFlow();
        using var startup = _serviceProvider.GetService<IInterceptorSubjectContext>()?.DeferHostedServiceStarts();

        IInterceptorSubject? subject = null;
        try
        {
            var json = new JsonObject { [TypeDiscriminatorPropertyName] = type.FullName }.ToJsonString();
            Deserialize(json, created => subject = created, naming);

            // Another type of the same name would give the wrong values.
            if (subject is null || subject.GetType() != type)
            {
                return null;
            }

            var options = Options.GetDefault(naming);
            using var document = JsonDocument.Parse(JsonSerializer.Serialize(GetConfigurable(subject), typeof(IConfigurable), options));
            return document.RootElement.Clone();
        }
        catch (Exception exception)
        {
            // Cached as null, so it is logged once per type.
            _serviceProvider.GetService<ILogger<ConfigurableSubjectSerializer>>()?.LogWarning(
                exception, "The default configuration of {Type} could not be read, so all its values are written and ReplaceConfiguration keeps the values of missing keys.", type.FullName);
            return null;
        }
        finally
        {
            if (subject is not null)
            {
                Release(subject);
            }
        }
    }

    /// <summary>
    /// Deserializes JSON to an IConfigurable using $type discriminator.
    /// Uses ActivatorUtilities for DI-aware construction.
    /// </summary>
    public IConfigurable? Deserialize(string json, ConfigurationNaming naming = ConfigurationNaming.JsonProperty) =>
        Deserialize(json, created: null, naming);

    /// <summary>
    /// Deserializes like <see cref="Deserialize(string, ConfigurationNaming)"/> and hands a new subject to
    /// <paramref name="created"/> before its configuration properties are set.
    /// </summary>
    /// <remarks>
    /// The subject is attached to the context from its constructor on. When setting a configuration property
    /// throws, this method throws and the callback is the only way to get the subject, which
    /// <see cref="Release"/> then detaches. Call <see cref="Release"/> only after this method has returned or thrown.
    /// </remarks>
    public IConfigurable? Deserialize(
        string json, Action<IInterceptorSubject>? created, ConfigurationNaming naming = ConfigurationNaming.JsonProperty) =>
        Deserialize(json, created, skipped: null, naming);

    /// <summary>
    /// Deserializes like <see cref="Deserialize(string, Action{IInterceptorSubject}, ConfigurationNaming)"/> and
    /// hands every configuration property whose value could not be applied to <paramref name="skipped"/>.
    /// </summary>
    /// <remarks>
    /// A value that does not convert is skipped and the property keeps its default, with and without the callback. When
    /// the constructor of a nested subject or a setter throws, this method throws once all other properties are set. A subject that was
    /// created inside its value before the conversion failed is in no property. If its constructor attached
    /// it to the context, <see cref="Release"/> of the returned subject does not detach it.
    /// A value that the JSON reader does not support, such as a subject without a type discriminator, makes
    /// this method throw a <see cref="NotSupportedException"/> without the callback. With the callback the
    /// property is skipped and handed to it like the others.
    /// </remarks>
    public IConfigurable? Deserialize(
        string json,
        Action<IInterceptorSubject>? created,
        Action<SkippedConfigurationProperty>? skipped,
        ConfigurationNaming naming = ConfigurationNaming.JsonProperty)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        // Extract $type discriminator. Only an object can have one.
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty(TypeDiscriminatorPropertyName, out var typeElement))
        {
            return null;
        }

        var typeName = typeElement.GetString();
        if (string.IsNullOrEmpty(typeName))
        {
            return null;
        }

        if (!_typeProvider.TryGetType(typeName, out var type) || !typeof(IConfigurable).IsAssignableFrom(type))
        {
            return null;
        }

        using var startup = _serviceProvider.GetService<IInterceptorSubjectContext>()?.DeferHostedServiceStarts();
        // Create instance using ActivatorUtilities for DI-aware construction
        var subject = (IConfigurable)ActivatorUtilities.CreateInstance(_serviceProvider, type);

        if (created is not null && subject is IInterceptorSubject interceptorSubject)
        {
            created(interceptorSubject);
        }

        var properties = subject is IInterceptorSubject registeredSubject && registeredSubject.TryGetRegisteredSubject() is not null
            ? GetProperties(registeredSubject)
            : GetPropertiesByReflection(subject);
        SetConfigurationProperties(subject, properties, root, defaults: null, previouslySkipped: [], skipped, naming)?.Throw();
        return subject;
    }

    /// <summary>
    /// Releases a subject that <see cref="Deserialize(string, ConfigurationNaming)"/> created and that is not used
    /// after all: detaches it and the subjects in its properties from the context, which stops their hosted
    /// services, and removes them from the holders of their secret keys, see <see cref="ReleaseSecrets"/>. A hosted service that was not
    /// started yet is stopped without having been started.
    /// </summary>
    /// <remarks>
    /// Does nothing for a subject that a property references. Such a subject is in the graph and leaves the
    /// context when the reference is removed.
    /// </remarks>
    public void Release(IInterceptorSubject subject)
    {
        if (subject.GetReferenceCount() > 0)
        {
            return;
        }

        ReleaseSecrets(subject);

        // The context the constructor got from the service provider is a fallback context of the subject.
        // Removing it is what detaches a subject that no property holds.
        if (_serviceProvider.GetService<IInterceptorSubjectContext>() is { } context)
        {
            subject.Context.RemoveFallbackContext(context);
        }
    }

    /// <summary>
    /// Removes the subject and the subjects in its configuration from the holders of their secret keys, for a subject that
    /// is no longer used, so that another subject that holds one of them keeps it when it changes its value. A subject in
    /// its configuration that something else references keeps its keys. The stored secrets are not removed.
    /// </summary>
    /// <remarks>Call it before the subject is detached from the context.</remarks>
    public void ReleaseSecrets(IInterceptorSubject subject)
    {
        if (_secrets is null)
        {
            return;
        }

        _secrets.Release(subject);
        foreach (var property in subject.GetConfigurationProperties())
        {
            foreach (var child in property.Children)
            {
                // Before the subject is detached, so its own property is the one reference of a child released with it.
                if (child.Subject.GetReferenceCount() <= 1)
                {
                    ReleaseSecrets(child.Subject);
                }
            }
        }
    }

    /// <summary>
    /// Replaces each plaintext secret in configuration JSON, whose root names its type with <c>$type</c>, by a reference
    /// to a new key of the <see cref="SecretStore"/>, and stores the values with one write. Returns false, with
    /// <paramref name="converted"/> being <paramref name="json"/>, when there is nothing to replace, when the text is not
    /// a JSON object of a known type, or without a <see cref="SecretStore"/> service.
    /// </summary>
    /// <exception cref="IOException">The secret store cannot be written. Nothing is stored.</exception>
    /// <exception cref="UnauthorizedAccessException">The secret store cannot be written. Nothing is stored.</exception>
    /// <exception cref="InvalidOperationException">
    /// A type in the configuration has a secret configuration property that is not a string property of a subject.
    /// </exception>
    public bool TryConvertSecrets(string json, ConfigurationNaming naming, out string converted)
    {
        converted = json;
        if (_secretConverter is null || ParseObject(json) is not { } root ||
            root[TypeDiscriminatorPropertyName] is not JsonValue discriminator ||
            !discriminator.TryGetValue<string>(out var typeName) ||
            !_typeProvider.TryGetType(typeName, out var type))
        {
            return false;
        }

        return TryConvertSecrets(root, type, naming, ref converted);
    }

    /// <summary>
    /// Replaces each plaintext secret in configuration JSON of <paramref name="type"/>, such as a block configuration whose
    /// type is given elsewhere, like <see cref="TryConvertSecrets(string, ConfigurationNaming, out string)"/>.
    /// </summary>
    /// <exception cref="IOException">The secret store cannot be written. Nothing is stored.</exception>
    /// <exception cref="UnauthorizedAccessException">The secret store cannot be written. Nothing is stored.</exception>
    /// <exception cref="InvalidOperationException">
    /// A type in the configuration has a secret configuration property that is not a string property of a subject.
    /// </exception>
    public bool TryConvertSecrets(string json, Type type, ConfigurationNaming naming, out string converted)
    {
        converted = json;
        return _secretConverter is not null && ParseObject(json) is { } root && TryConvertSecrets(root, type, naming, ref converted);
    }

    private bool TryConvertSecrets(JsonObject root, Type type, ConfigurationNaming naming, ref string converted)
    {
        if (!_secretConverter!.TryConvert(root, type, Options.Get(naming), naming))
        {
            return false;
        }

        converted = root.ToJsonString(IndentedOptions);
        return true;
    }

    private static JsonObject? ParseObject(string json)
    {
        try
        {
            // Rejected here: a JsonObject would throw an ArgumentException for a duplicate property on first access.
            return JsonNode.Parse(json, documentOptions: NoDuplicatePropertiesOptions) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IEnumerable<ConfigurationProperty> GetProperties(IInterceptorSubject subject) =>
        subject.GetConfigurationProperties().Select(property => new ConfigurationProperty(
            property.Name, property.Type, SecretReferences.IsSecret(property), property.SetValue)
        {
            IsResetWhenUnreadable = property.ReflectionAttributes.Any(attribute => attribute is ConfigurationAttribute { ResetWhenUnreadable: true })
        });

    // For a subject without a registry.
    private static IEnumerable<ConfigurationProperty> GetPropertiesByReflection(IConfigurable subject) =>
        subject.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.CanWrite && property.GetCustomAttributes(typeof(ConfigurationAttribute), true).Length > 0)
            .Select(property => new ConfigurationProperty(
                property.Name, property.PropertyType, SecretReferences.IsSecret(property), value => property.SetValue(subject, value)));

    /// <summary>
    /// Sets <paramref name="properties"/> of a subject from <paramref name="root"/>, and a property that
    /// <paramref name="root"/> does not have from <paramref name="defaults"/> when they are given. Hands every property
    /// whose value could not be applied to <paramref name="skipped"/> after all others are set. One that is in
    /// <paramref name="previouslySkipped"/> too and was changed since stays changed.
    /// </summary>
    /// <returns>
    /// The first failure other than a value that does not convert, such as of the constructor of a nested subject or of a
    /// setter, or null. Without <paramref name="skipped"/> also that of a value that the JSON reader does not support.
    /// </returns>
    private ExceptionDispatchInfo? SetConfigurationProperties(
        object subject,
        IEnumerable<ConfigurationProperty> properties,
        JsonElement root,
        JsonElement? defaults,
        IReadOnlyCollection<SkippedConfigurationProperty> previouslySkipped,
        Action<SkippedConfigurationProperty>? skipped,
        ConfigurationNaming naming)
    {
        ExceptionDispatchInfo? failure = null;
        List<(SkippedConfigurationProperty Property, bool IsInRoot)>? skippedProperties = null;
        var options = Options.Get(naming);

        // Those that must not stay in effect first: who reads the subject meanwhile must not see a new value of another
        // property together with an old one of these, such as an added plugin with the old feeds.
        var values = properties.OrderByDescending(property => property.IsResetWhenUnreadable).Select(ReadValue).OfType<ConfigurationValue>();

        // Creating a value can take long, and somebody can change a skipped property meanwhile. So all values are created
        // before any is set: what has changed by then was not changed by the setter of another property.
        IReadOnlyCollection<SkippedConfigurationProperty> changed = [];
        if (previouslySkipped.Count > 0)
        {
            values = values.ToList();
            changed = GetChanged((IInterceptorSubject)subject, previouslySkipped, naming);
        }

        foreach (var value in values)
        {
            var property = value.Property;
            var exception = value.Exception;
            if (exception is null)
            {
                try
                {
                    if (property.IsSecret && _secrets is not null)
                    {
                        // A subject: EnsureSupported threw for any other type.
                        _secrets.Read((IInterceptorSubject)subject, property.Name, value.Value, property, static (_, target, resolved) => target.Set(resolved));
                    }
                    else
                    {
                        property.Set(value.Value);
                    }

                    continue;
                }
                catch (Exception setterException)
                {
                    exception = setterException;
                }
            }

            // Not thrown at once: the caller must learn of every skipped value, because a save would lose the others.
            var isConverted = value.Exception is null;
            if (isConverted || !(exception is JsonException || (exception is NotSupportedException && skipped is not null)))
            {
                failure ??= ExceptionDispatchInfo.Capture(exception);
            }

            if (property.IsResetWhenUnreadable && defaults is { } defaultValues)
            {
                property.Set(defaultValues.TryGetProperty(GetJsonName(property.Name, naming), out var defaultValue) ? defaultValue.Deserialize(property.Type, options) : null);
            }

            if (skipped is not null)
            {
                // What a constructor threw is wrapped by reflection, and by the JSON reader when it looks like an exception of
                // the reader itself, whose own inner exception was never thrown and so has no stack trace. Not by its source:
                // a constructor inlined into the reader, as in a release build, has that of the reader.
                var cause = exception is TargetInvocationException or NotSupportedException ? exception.InnerException ?? exception : exception;
                var isCreationFailed = !isConverted && cause is not JsonException && cause.StackTrace is not null;
                (skippedProperties ??= []).Add((new SkippedConfigurationProperty(property.Name, property.Type, value.Json, isCreationFailed ? cause : exception)
                {
                    IsCreationFailed = isCreationFailed,

                    // With the options that failed to read the value, so that a type added meanwhile counts as unknown.
                    UnknownTypeNames = value.IsInRoot ? UnknownTypeNames.Find(value.Json, property.Type, options) : []
                }, value.IsInRoot));
            }
        }

        foreach (var (property, isInRoot) in skippedProperties ?? [])
        {
            // Only now, because the setter of another property can change this one.
            skipped!(isInRoot && subject is IInterceptorSubject interceptorSubject
                ? property with
                {
                    CurrentJson = changed.FirstOrDefault(previous => previous.PropertyName == property.PropertyName)?.CurrentJson ??
                                  SerializeCurrent(interceptorSubject, property.PropertyName, property.PropertyType, naming)
                }
                : property);
        }

        return failure;

        // Null for a property without a value.
        ConfigurationValue? ReadValue(ConfigurationProperty property)
        {
            // Checked before the value is looked up, so a type with an unsupported secret fails for every file.
            if (property.IsSecret)
            {
                SecretReferences.EnsureSupported(subject.GetType(), property.Name, property.Type);
            }

            var jsonName = GetJsonName(property.Name, naming);
            var isInRoot = root.TryGetProperty(jsonName, out var jsonValue);
            if (!isInRoot && defaults is null)
            {
                return null;
            }

            // Defaults are written without nulls, so a key they do not have has a null default.
            var json = isInRoot || defaults!.Value.TryGetProperty(jsonName, out jsonValue) ? jsonValue.GetRawText() : "null";
            try
            {
                return new ConfigurationValue(property, json, isInRoot, JsonSerializer.Deserialize(json, property.Type, options), Exception: null);
            }
            catch (Exception exception)
            {
                return new ConfigurationValue(property, json, isInRoot, Value: null, exception);
            }
        }
    }

    /// <summary>
    /// Describes the properties that a method of this class handed to its callback for skipped properties, each by
    /// its key in JSON with the given naming.
    /// </summary>
    public static string DescribeSkippedProperties(
        IEnumerable<SkippedConfigurationProperty> skipped,
        ConfigurationNaming naming = ConfigurationNaming.JsonProperty) =>
        string.Join("; ", skipped.Select(property =>
            $"the value of '{GetJsonName(property.PropertyName, naming)}' could not be applied: {property.Exception.Message}"));

    /// <summary>
    /// Checks whether a JSON value converts to the given property type with the options that
    /// <see cref="Deserialize(string, ConfigurationNaming)"/> and
    /// <see cref="UpdateConfiguration(IInterceptorSubject, string, ConfigurationNaming)"/> use
    /// for <paramref name="naming"/>.
    /// </summary>
    /// <remarks>
    /// Use it to check a value before one of the methods that skip a value that does not convert.
    /// </remarks>
    public bool CanDeserialize(
        string json, Type propertyType, ConfigurationNaming naming = ConfigurationNaming.JsonProperty)
    {
        try
        {
            JsonSerializer.Deserialize(json, propertyType, Options.Get(naming));
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Updates a subject's configuration properties from JSON.
    /// Uses same options as Serialize/Deserialize for consistent property handling.
    /// Note: STJ doesn't support populating existing objects, so we deserialize each property individually.
    /// </summary>
    public void UpdateConfiguration(
        IInterceptorSubject subject, string json, ConfigurationNaming naming = ConfigurationNaming.JsonProperty) =>
        UpdateConfiguration(subject, json, skipped: null, naming);

    /// <summary>
    /// Updates like <see cref="UpdateConfiguration(IInterceptorSubject, string, ConfigurationNaming)"/> and hands
    /// every configuration property whose value could not be applied to <paramref name="skipped"/>.
    /// </summary>
    /// <remarks>
    /// A value that does not convert is skipped and the property keeps its value, with and without the callback. When the
    /// constructor of a nested subject or a setter throws, this method throws once all other properties are set. A value that the JSON reader does not support, such as a subject
    /// without a type discriminator, makes this method throw a <see cref="NotSupportedException"/> without
    /// the callback. With the callback the property is skipped and handed to it like the others.
    /// </remarks>
    public void UpdateConfiguration(
        IInterceptorSubject subject,
        string json,
        Action<SkippedConfigurationProperty>? skipped,
        ConfigurationNaming naming = ConfigurationNaming.JsonProperty)
    {
        using var document = JsonDocument.Parse(json);
        SetConfigurationProperties(subject, GetProperties(subject), document.RootElement, defaults: null, previouslySkipped: [], skipped, naming)?.Throw();
    }

    /// <summary>
    /// Updates like <see cref="UpdateConfiguration(IInterceptorSubject, string, Action{SkippedConfigurationProperty}, ConfigurationNaming)"/>
    /// and gives every configuration property that the JSON does not have the value of a new subject of its type,
    /// see <see cref="GetDefaultConfiguration"/>, so that the subject holds what a subject created from the JSON holds,
    /// apart from a value that could not be applied: its property keeps its value, or takes the default when it is marked
    /// with <see cref="ConfigurationAttribute.ResetWhenUnreadable"/>.
    /// </summary>
    /// <remarks>
    /// Does not throw for a value that could not be applied, whatever the reason, so that the caller can let the subject
    /// apply the others.
    /// For a type without a default configuration, a property that the JSON does not have keeps its value.
    /// Pass what the subject skipped when it read its configuration last as <paramref name="previouslySkipped"/>, so that a
    /// property that was changed since and is skipped again still counts as changed for a save.
    /// </remarks>
    public void ReplaceConfiguration(
        IInterceptorSubject subject,
        string json,
        IReadOnlyCollection<SkippedConfigurationProperty> previouslySkipped,
        Action<SkippedConfigurationProperty> skipped,
        ConfigurationNaming naming = ConfigurationNaming.JsonProperty)
    {
        using var document = JsonDocument.Parse(json);
        var defaults = GetDefaultConfiguration(subject.GetType(), naming);
        SetConfigurationProperties(subject, GetProperties(subject), document.RootElement, defaults, previouslySkipped, skipped, naming);
    }

    private readonly record struct ConfigurationProperty(string Name, Type Type, bool IsSecret, Action<object?> Set)
    {
        public bool IsResetWhenUnreadable { get; init; }
    }

    /// <param name="Property">The property that gets the value.</param>
    /// <param name="Json">The JSON text of the value.</param>
    /// <param name="IsInRoot">Whether the configuration has the value, and not only the defaults.</param>
    /// <param name="Value">The value, when <paramref name="Exception"/> is null.</param>
    /// <param name="Exception">Why the value could not be created.</param>
    private sealed record ConfigurationValue(ConfigurationProperty Property, string Json, bool IsInRoot, object? Value, Exception? Exception);

    // The default options have no secret hook: a default holds the plaintext default of a secret, so that it is never
    // stored under a key that a subject filled from it would then change for every other subject. A default is compared
    // and applied, never written to a file. Without a SecretStore service they are the same instances as the others.
    private sealed record OptionsSnapshot(
        IReadOnlyCollection<Type> Types,
        JsonSerializerOptions JsonProperty,
        JsonSerializerOptions CSharpProperty,
        JsonSerializerOptions JsonPropertyDefault,
        JsonSerializerOptions CSharpPropertyDefault)
    {
        public JsonSerializerOptions Get(ConfigurationNaming naming) =>
            naming == ConfigurationNaming.JsonProperty ? JsonProperty : CSharpProperty;

        public JsonSerializerOptions GetDefault(ConfigurationNaming naming) =>
            naming == ConfigurationNaming.JsonProperty ? JsonPropertyDefault : CSharpPropertyDefault;
    }
}
