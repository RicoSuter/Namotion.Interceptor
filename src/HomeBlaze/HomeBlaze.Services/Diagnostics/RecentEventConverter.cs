using System.Buffers;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Services.Display;
using HomeBlaze.Services.Messaging;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;

namespace HomeBlaze.Services.Diagnostics;

/// <summary>
/// Converts a published event into the entry of the recent event log. Runs on the system loop, never on the publishing thread.
/// </summary>
internal static class RecentEventConverter
{
    /// <summary>The largest payload JSON in UTF-8 bytes; a larger one is replaced by a placeholder.</summary>
    public const int MaximumPayloadSize = 4096;

    private static readonly JsonSerializerOptions SharedOptions = CreateOptions(typeInfoResolver: null);

    // Options cache a type info per serialized type, which would keep the types of an unloaded plugin alive, so a
    // collectible assembly gets its own options that die with it. Each gets its own resolver because options with equal
    // settings share one cache.
    private static readonly ConditionalWeakTable<Assembly, JsonSerializerOptions> OptionsByCollectibleAssembly = new();

    // Weak so that the event types of an unloaded plugin are not kept alive. Separate tables, so that one failure does
    // not hide the first log of the other.
    private static readonly ConditionalWeakTable<Type, object> LoggedEventTypes = new();
    private static readonly ConditionalWeakTable<Type, object> LoggedPathEventTypes = new();

    // Text is HTML encoded where it is shown and read as JSON elsewhere, so only what JSON requires is escaped, which
    // also keeps the size limit on the readable text.
    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // The resolver of the payload being written, for the subjects nested in its values. Set only around writing on the
    // converting thread, because the options and their converter are shared.
    [ThreadStatic]
    private static ISubjectPathResolver? _currentResolver;

    /// <summary>
    /// Converts the event; never throws for an event whose payload cannot be serialized or whose source path cannot be resolved.
    /// </summary>
    public static RecentEventEntry Convert(SubjectEvent item, ISubjectPathResolver? resolver, ILogger logger)
    {
        var eventType = item.Event.GetType();

        string? subjectPath;
        try
        {
            subjectPath = resolver?.GetPath(item.Source, PathStyle.Canonical);
        }
        catch (Exception exception)
        {
            if (LoggedPathEventTypes.TryAdd(eventType, string.Empty))
            {
                logger.LogDebug(exception, "The subject path of an event of type {EventType} cannot be resolved.", eventType.FullName);
            }

            subjectPath = null;
        }

        JsonElement payload;
        try
        {
            payload = WritePayload(item.Event, eventType, resolver);
        }
        catch (Exception exception)
        {
            if (exception is TargetInvocationException { InnerException: { } inner })
            {
                exception = inner;
            }

            if (LoggedEventTypes.TryAdd(eventType, string.Empty))
            {
                logger.LogDebug(exception, "The payload of events of type {EventType} cannot be serialized.", eventType.FullName);
            }

            payload = CreatePlaceholder("$error", exception.GetType().FullName ?? exception.GetType().Name);
        }

        return new RecentEventEntry(item.Event.Timestamp, subjectPath, item.Source.GetType().Name, eventType.Name, payload);
    }

    private static JsonElement WritePayload(IEvent @event, Type eventType, ISubjectPathResolver? resolver)
    {
        var buffer = new ArrayBufferWriter<byte>();
        _currentResolver = resolver;
        try
        {
            using var writer = new Utf8JsonWriter(buffer, WriterOptions);
            writer.WriteStartObject();
            foreach (var member in SubjectEvents.GetPayloadMembers(eventType).OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                var value = member.Value.GetValue(@event);
                if (value is not null && SecretValueTypes.HoldsSecret(value))
                {
                    continue;
                }

                writer.WritePropertyName(JsonNamingPolicy.CamelCase.ConvertName(member.Key));
                if (value is null)
                {
                    writer.WriteNullValue();
                }
                else if (value is IInterceptorSubject subject)
                {
                    WriteSubject(writer, subject, resolver);
                }
                else
                {
                    var runtimeType = value.GetType();
                    JsonSerializer.Serialize(writer, value, runtimeType, GetOptions(runtimeType));
                }
            }

            writer.WriteEndObject();
        }
        finally
        {
            _currentResolver = null;
        }

        if (buffer.WrittenCount > MaximumPayloadSize)
        {
            return CreatePlaceholder("$truncated", true, "size", buffer.WrittenCount);
        }

        using var document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    // A subject is written as its path and never walked into, so its members, secret ones included, stay out of the payload.
    private static void WriteSubject(Utf8JsonWriter writer, IInterceptorSubject subject, ISubjectPathResolver? resolver)
    {
        var path = resolver?.GetPath(subject, PathStyle.Canonical);
        if (path is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(path);
        }
    }

    private static JsonElement CreatePlaceholder(string name, string value)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(name, value);
            writer.WriteEndObject();
        }

        return Parse(buffer);
    }

    private static JsonElement CreatePlaceholder(string name, bool value, string sizeName, int size)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteBoolean(name, value);
            writer.WriteNumber(sizeName, size);
            writer.WriteEndObject();
        }

        return Parse(buffer);
    }

    private static JsonElement Parse(ArrayBufferWriter<byte> buffer)
    {
        using var document = JsonDocument.Parse(buffer.WrittenMemory);
        return document.RootElement.Clone();
    }

    private static JsonSerializerOptions GetOptions(Type valueType)
    {
        var assembly = valueType.Assembly;
        return assembly.IsCollectible
            ? OptionsByCollectibleAssembly.GetValue(assembly, static _ => CreateOptions(new DefaultJsonTypeInfoResolver()))
            : SharedOptions;
    }

    private static JsonSerializerOptions CreateOptions(IJsonTypeInfoResolver? typeInfoResolver) => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        IncludeFields = false,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        MaxDepth = 8,
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = typeInfoResolver,
        Converters = { new NestedSubjectConverter(), new JsonStringEnumConverter() }
    };

    /// <summary>
    /// Writes a subject nested in a payload value as its path. A value declared as another interface is written as its
    /// runtime type, as a top-level member is, so a subject behind that interface is found too, or as null when that type
    /// holds a secret.
    /// </summary>
    private sealed class NestedSubjectConverter : JsonConverter<object>
    {
        public override bool CanConvert(Type typeToConvert) =>
            typeof(IInterceptorSubject).IsAssignableFrom(typeToConvert) ||
            (typeToConvert.IsInterface && !typeof(IEnumerable).IsAssignableFrom(typeToConvert));

        public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            if (value is IInterceptorSubject subject)
            {
                WriteSubject(writer, subject, _currentResolver);
            }
            else if (SecretValueTypes.HoldsSecret(value))
            {
                // The runtime type can have members the interface hides, so it gets the secret check of a top-level member.
                writer.WriteNullValue();
            }
            else
            {
                JsonSerializer.Serialize(writer, value, value.GetType(), options);
            }
        }
    }
}
