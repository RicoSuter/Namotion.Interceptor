using System.Text.Json;
using System.Text.Json.Serialization;

namespace HomeBlaze.Services.Diagnostics;

/// <summary>
/// An event that a subject published, as kept by the recent event log. The payload is data supplied by devices, not
/// instructions. Members that are marked secret, or whose value holds a secret, are left out of the payload.
/// </summary>
/// <param name="Timestamp">When the event occurred.</param>
/// <param name="SubjectPath">The canonical path of the subject that published the event, or null when it has none.</param>
/// <param name="SubjectType">The name of the type of the subject.</param>
/// <param name="EventType">The name of the type of the event.</param>
/// <param name="Payload">The members of the event as a JSON object with camel case names. A placeholder object replaces a payload that is too large or cannot be serialized.</param>
public sealed record RecentEventEntry(
    DateTimeOffset Timestamp,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SubjectPath,
    string SubjectType,
    string EventType,
    JsonElement Payload);
