using System.Globalization;
using System.Text.Json;
using Namotion.Matter.Values;

namespace Namotion.Matter.Server.Protocol;

/// <summary>
/// Writes values in the matterjs-server JSON form, where struct fields are keyed by tag in attribute values and by
/// name in command payloads.
/// </summary>
internal sealed class JsonMatterValueWriter : IMatterValueWriter
{
    private const int MaxDepth = 64;

    private readonly Utf8JsonWriter _writer;
    private readonly int _startDepth;
    private readonly bool _keyFieldsByTag;

    // Bit n is set when the container at payload depth n + 1 is a list rather than a struct.
    private ulong _lists;
    private bool _hasValue;
    private bool _hasFieldName;

    // Once set, writes are dropped: Utf8JsonWriter would close the enclosing object, or fail with InvalidOperationException.
    private string? _mistake;

    private JsonMatterValueWriter(Utf8JsonWriter writer, bool keyFieldsByTag)
    {
        _writer = writer;
        _startDepth = writer.CurrentDepth;
        _keyFieldsByTag = keyFieldsByTag;
    }

    /// <summary>Writes a property with a payload as its value; a null payload is written as an empty struct.</summary>
    /// <param name="writer">The JSON writer.</param>
    /// <param name="propertyName">The property name.</param>
    /// <param name="payload">The payload.</param>
    /// <param name="keyFieldsByTag">Whether struct fields are keyed by tag, as in attribute values, rather than by name, as in command payloads.</param>
    /// <exception cref="ArgumentException">The payload is malformed, see <see cref="WriteValue"/>.</exception>
    public static void WriteProperty(Utf8JsonWriter writer, string propertyName, IMatterPayload? payload, bool keyFieldsByTag)
    {
        writer.WritePropertyName(propertyName);
        WriteValue(writer, payload ?? MatterPayload.Empty, keyFieldsByTag);
    }

    /// <summary>Writes a payload as the next value.</summary>
    /// <exception cref="ArgumentException">
    /// The payload wrote no value or more than one, left a struct or list open, closed one it did not open or with the
    /// end of the other kind, nested structs and lists deeper than 64 levels, wrote a field name outside a struct or
    /// without a value, or a struct field without a name.
    /// </exception>
    public static void WriteValue(Utf8JsonWriter writer, IMatterPayload payload, bool keyFieldsByTag)
    {
        var valueWriter = new JsonMatterValueWriter(writer, keyFieldsByTag);
        payload.Write(valueWriter);
        var mistake = valueWriter._mistake
            ?? (writer.CurrentDepth != valueWriter._startDepth ? "The payload left a struct or list open." : null)
            ?? (valueWriter._hasValue ? null : "The payload wrote no value.");
        if (mistake is not null)
        {
            throw new ArgumentException(mistake, nameof(payload));
        }
    }

    public void WriteNull() => Value()?.WriteNullValue();

    public void WriteBoolean(bool value) => Value()?.WriteBooleanValue(value);

    public void WriteInt64(long value) => Value()?.WriteNumberValue(value);

    public void WriteUInt64(ulong value) => Value()?.WriteNumberValue(value);

    public void WriteDouble(double value) => Value()?.WriteNumberValue(value);

    public void WriteString(string value) => Value()?.WriteStringValue(value);

    public void WriteBytes(ReadOnlySpan<byte> value) => Value()?.WriteBase64StringValue(value);

    public void WriteStartStruct() => Open(isList: false)?.WriteStartObject();

    public void WriteEndStruct() => Close(isList: false)?.WriteEndObject();

    public void WriteStartList() => Open(isList: true)?.WriteStartArray();

    public void WriteEndList() => Close(isList: true)?.WriteEndArray();

    public void WriteFieldName(uint tag, string name)
    {
        if (FieldName() is not { } writer)
        {
            return;
        }

        if (_keyFieldsByTag)
        {
            Span<byte> tagText = stackalloc byte[10];
            tag.TryFormat(tagText, out var written, provider: CultureInfo.InvariantCulture);
            writer.WritePropertyName(tagText[..written]);
        }
        else
        {
            writer.WritePropertyName(name);
        }
    }

    private int Depth => _writer.CurrentDepth - _startDepth;

    private bool IsInList => (_lists & (1UL << (Depth - 1))) != 0;

    /// <summary>Starts a value; returns the writer, or null once a mistake is recorded.</summary>
    private Utf8JsonWriter? Value()
    {
        if (_mistake is not null)
        {
            return null;
        }

        if (Depth == 0)
        {
            if (_hasValue)
            {
                return Fail("The payload wrote more than one value.");
            }

            _hasValue = true;
        }
        else if (!_hasFieldName && !IsInList)
        {
            return Fail("The payload wrote a struct field without a name.");
        }

        _hasFieldName = false;
        return _writer;
    }

    private Utf8JsonWriter? Open(bool isList)
    {
        if (Value() is null)
        {
            return null;
        }

        if (Depth == MaxDepth)
        {
            return Fail("The payload nests structs and lists deeper than 64 levels.");
        }

        _lists = isList ? _lists | (1UL << Depth) : _lists & ~(1UL << Depth);
        return _writer;
    }

    /// <summary>Ends a struct or list; returns the writer, or null once a mistake is recorded.</summary>
    private Utf8JsonWriter? Close(bool isList)
    {
        if (_mistake is not null)
        {
            return null;
        }

        if (Depth == 0)
        {
            return Fail("The payload closed a struct or list it did not open.");
        }

        if (IsInList != isList)
        {
            return Fail("The payload closed a struct with the end of a list, or a list with the end of a struct.");
        }

        return _hasFieldName ? Fail("The payload wrote a field name without a value.") : _writer;
    }

    private Utf8JsonWriter? FieldName()
    {
        if (_mistake is not null)
        {
            return null;
        }

        if (Depth == 0 || IsInList)
        {
            return Fail("The payload wrote a field name outside a struct.");
        }

        if (_hasFieldName)
        {
            return Fail("The payload wrote a field name without a value.");
        }

        _hasFieldName = true;
        return _writer;
    }

    private Utf8JsonWriter? Fail(string mistake)
    {
        _mistake = mistake;
        return null;
    }
}
