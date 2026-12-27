using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Services.Secrets;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Services.Serialization;

/// <summary>
/// JSON type info resolver that:
/// - Sets up polymorphism for IConfigurable with $type discriminator
/// - Writes only the properties marked [Configuration], on IConfigurable types and on plain value objects alike, so a
///   property of a value object without the attribute is not written
/// - Writes a [JsonExtensionData] property, which holds the keys a type read without a property of its own, back unfiltered
/// - Reads a key that names a property without [Configuration] into the [JsonExtensionData] property of an IConfigurable
///   type that has one, instead of reading it without effect
/// - Creates IConfigurable types that have no parameterless constructor through the service provider
/// - Names every property by its declared name when the naming is <see cref="ConfigurationNaming.CSharpProperty"/>
/// - Activates the hosted service of every ISubjectHostedServiceFactory subject it deserializes inside
///   <see cref="BeginActivatingHostedServices"/>, at any depth
/// </summary>
public class ConfigurationJsonTypeInfoResolver : DefaultJsonTypeInfoResolver
{
    private readonly TypeProvider _typeProvider;
    private readonly IServiceProvider _serviceProvider;
    private readonly ConfigurationNaming _naming;

    /// <summary>
    /// Whether a subject deserialized on this thread has its hosted service activated. Per thread, because a
    /// conversion that only checks whether a value converts must not leave a running service behind.
    /// </summary>
    [ThreadStatic]
    private static bool _activatesHostedServices;

    /// <summary>
    /// Turns secret values into references and back. Null leaves secret values as they are.
    /// </summary>
    internal SecretReferences? Secrets { get; init; }

    /// <param name="typeProvider">The types that a <c>$type</c> discriminator can name.</param>
    /// <param name="serviceProvider">Creates the configurable types that have no parameterless constructor.</param>
    /// <param name="naming">
    /// With <see cref="ConfigurationNaming.CSharpProperty"/> every property gets its declared name, whatever the
    /// naming policy of the options is. With <see cref="ConfigurationNaming.JsonProperty"/> the names are left
    /// to the options.
    /// </param>
    public ConfigurationJsonTypeInfoResolver(
        TypeProvider typeProvider,
        IServiceProvider serviceProvider,
        ConfigurationNaming naming = ConfigurationNaming.JsonProperty)
    {
        _typeProvider = typeProvider;
        _serviceProvider = serviceProvider;
        _naming = naming;
    }

    public override JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options)
    {
        var typeInfo = base.GetTypeInfo(type, options);

        // Set up polymorphism on IConfigurable and IInterceptorSubject base types, and on abstract configurable classes,
        // which a property can only hold through one of their concrete subclasses.
        if (type == typeof(IConfigurable) || type == typeof(IInterceptorSubject) || IsAbstractConfigurableClass(type))
        {
            typeInfo.PolymorphismOptions = new JsonPolymorphismOptions
            {
                TypeDiscriminatorPropertyName = ConfigurableSubjectSerializer.TypeDiscriminatorPropertyName,
                IgnoreUnrecognizedTypeDiscriminators = false,
                UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization
            };

            // Register all IConfigurable implementations from TypeProvider that the property can hold
            foreach (var derivedType in _typeProvider.Types
                .Where(t => typeof(IConfigurable).IsAssignableFrom(t)
                            && type.IsAssignableFrom(t)
                            && t is { IsAbstract: false, IsInterface: false }))
            {
                typeInfo.PolymorphismOptions.DerivedTypes.Add(
                    new JsonDerivedType(derivedType, derivedType.FullName!));
            }
        }

        // CreateObject is null for a type without a parameterless constructor. The serializer then binds the
        // constructor parameters to JSON properties and throws on a parameter that is a dependency, so a
        // subject nested in the configuration of another one is created the way the root of a configuration is.
        if (typeInfo is { Kind: JsonTypeInfoKind.Object, CreateObject: null } &&
            type is { IsAbstract: false, IsInterface: false } &&
            typeof(IConfigurable).IsAssignableFrom(type))
        {
            typeInfo.CreateObject = () => ActivatorUtilities.CreateInstance(_serviceProvider, type);
        }

        if (typeInfo.Kind == JsonTypeInfoKind.Object &&
            typeof(ISubjectHostedServiceFactory).IsAssignableFrom(type) &&
            typeof(IInterceptorSubject).IsAssignableFrom(type))
        {
            // OnDeserialized runs once the object's properties are populated, so the service the activation
            // creates reads configured values. Chained, because the default resolver puts a type's
            // IJsonOnDeserialized callback here.
            var onDeserialized = typeInfo.OnDeserialized;
            var serviceProvider = _serviceProvider;
            typeInfo.OnDeserialized = subject =>
            {
                onDeserialized?.Invoke(subject);
                if (_activatesHostedServices)
                {
                    ((IInterceptorSubject)subject).ActivateHostedService(serviceProvider);
                }
            };
        }

        if (typeInfo.Kind == JsonTypeInfoKind.Object && typeof(IConfigurable).IsAssignableFrom(type) &&
            typeInfo.Properties.Any(property => property.IsExtensionData))
        {
            RemovePropertiesWithoutConfiguration(typeInfo);
        }

        // Filter [Configuration] properties for all object types
        if (typeInfo.Kind == JsonTypeInfoKind.Object)
        {
            string? unsupportedSecretMessage = null;
            foreach (var property in typeInfo.Properties)
            {
                var propertyName = (property.AttributeProvider as MemberInfo)?.Name ?? property.Name;

                // Also replaces an explicit JSON name, which options without a naming policy would keep.
                if (_naming == ConfigurationNaming.CSharpProperty)
                {
                    property.Name = propertyName;
                }

                if (property.IsExtensionData)
                {
                    continue;
                }

                if (property.AttributeProvider is PropertyInfo propertyInfo && SecretReferences.IsSecret(propertyInfo))
                {
                    // Also without a store, so that the same type fails whether or not secrets are stored.
                    if (SecretReferences.GetUnsupportedMessage(type, propertyInfo.Name, propertyInfo.PropertyType) is { } message)
                    {
                        unsupportedSecretMessage ??= message;
                    }
                    else if (Secrets is { } secrets)
                    {
                        WrapSecret(property, propertyInfo.Name, secrets);
                    }
                }

                var ignoreNulls = options.DefaultIgnoreCondition == JsonIgnoreCondition.WhenWritingNull;
                property.ShouldSerialize = (parent, value) =>
                {
                    // Respect WhenWritingNull since setting ShouldSerialize overrides default behavior
                    if (ignoreNulls && value is null)
                        return false;

                    if (parent is IInterceptorSubject subject)
                    {
                        var registered = subject.TryGetRegisteredSubject();
                        if (registered != null)
                        {
                            var registeredProperty = registered.TryGetProperty(propertyName);
                            return registeredProperty?.TryGetAttribute(KnownAttributes.Configuration) != null;
                        }
                    }

                    // For non-subject types (value objects) or subjects without registry, fall back to reflection
                    return HasConfigurationAttribute(property);
                };
            }

            if (unsupportedSecretMessage is not null)
            {
                // Thrown when the type is used, not here: the type info of IConfigurable builds that of every registered
                // type, so throwing here would fail every type.
                Action<object> fail = _ => throw new InvalidOperationException(unsupportedSecretMessage);
                typeInfo.OnSerializing = fail;
                typeInfo.OnDeserializing = fail;
            }
        }

        return typeInfo;
    }

    /// <summary>
    /// Activates the hosted services of the subjects deserialized on this thread until
    /// <see cref="EndActivatingHostedServices"/>, which must be called in a finally with the returned value.
    /// </summary>
    internal static bool BeginActivatingHostedServices()
    {
        var previous = _activatesHostedServices;
        _activatesHostedServices = true;
        return previous;
    }

    /// <summary>Restores what <see cref="BeginActivatingHostedServices"/> returned.</summary>
    internal static void EndActivatingHostedServices(bool previous) => _activatesHostedServices = previous;

    // Only wrapped for a property of a subject, see SecretReferences.EnsureSupported. The getter serves every write, also
    // of the overload of the serializer that excludes properties. The setter only serves subjects nested in a
    // configuration: the serializer sets the properties of the subject it reads itself.
    // The getter runs before ShouldSerialize, so a value that ShouldSerialize drops still leaves an unused store entry.
    private static void WrapSecret(JsonPropertyInfo property, string propertyName, SecretReferences secrets)
    {
        if (property.Get is { } get)
        {
            property.Get = owner => secrets.Write((IInterceptorSubject)owner, propertyName, get);
        }

        if (property.Set is { } set)
        {
            property.Set = (owner, value) => secrets.Read(
                (IInterceptorSubject)owner, propertyName, value, set, static (subject, setValue, resolved) => setValue(subject, resolved));
        }
    }

    private static void RemovePropertiesWithoutConfiguration(JsonTypeInfo typeInfo)
    {
        for (var index = typeInfo.Properties.Count - 1; index >= 0; index--)
        {
            var property = typeInfo.Properties[index];
            if (!property.IsExtensionData && !HasConfigurationAttribute(property))
            {
                typeInfo.Properties.RemoveAt(index);
            }
        }
    }

    private static bool HasConfigurationAttribute(JsonPropertyInfo property) =>
        property.AttributeProvider?.GetCustomAttributes(typeof(ConfigurationAttribute), true).Length > 0;

    private static bool IsAbstractConfigurableClass(Type type) =>
        type is { IsClass: true, IsAbstract: true } && typeof(IConfigurable).IsAssignableFrom(type);
}
