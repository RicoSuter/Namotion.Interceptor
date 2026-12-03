using System.Text.Json;

namespace Namotion.Matter.Server;

/// <summary>Writes values in the matterjs-server JSON form, where struct fields are keyed by name.</summary>
internal sealed class JsonMatterValueWriter : IMatterValueWriter
{
    private const int MaxDepth = 64;

    private readonly Utf8JsonWriter _writer;
    private readonly int _depth;

    // Bit n is set when the container at payload depth n + 1 is a list rather than a struct.
    private ulong _lists;
    private bool _hasValue;
    private bool _hasFieldName;

    // Once set, writes are dropped: Utf8JsonWriter would close the enclosing object, or fail with InvalidOperationException.
    private string? _mistake;

    private JsonMatterValueWriter(Utf8JsonWriter writer)
    {
        _writer = writer;
        _depth = writer.CurrentDepth;
    }

    /// <summary>Writes a property with a payload as its value; a null payload is written as an empty struct.</summary>
    /// <exception cref="ArgumentException">The payload is malformed, see <see cref="WriteValue"/>.</exception>
    public static void WriteProperty(Utf8JsonWriter writer, string propertyName, IMatterPayload? payload)
    {
        writer.WritePropertyName(propertyName);
        WriteValue(writer, payload ?? MatterPayload.Empty);
    }

    /// <summary>Writes a payload as the next value.</summary>
    /// <exception cref="ArgumentException">
    /// The payload wrote no value or more than one, left a struct or list open, closed one it did not open or with the
    /// end of the other kind, wrote a field name outside a struct or without a value, or a struct field without a name.
    /// </exception>
    public static void WriteValue(Utf8JsonWriter writer, IMatterPayload payload)
    {
        var valueWriter = new JsonMatterValueWriter(writer);
        payload.Write(valueWriter);
        var mistake = valueWriter._mistake;
        if (mistake is null && writer.CurrentDepth != valueWriter._depth)
        {
            mistake = "The payload left a struct or list open.";
        }
        else if (mistake is null && !valueWriter._hasValue)
        {
            mistake = "The payload wrote no value.";
        }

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

    public void WriteFieldName(uint tag, string name) => FieldName()?.WritePropertyName(name);

    private int Depth => _writer.CurrentDepth - _depth;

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
        var depth = Depth;
        if (Value() is null)
        {
            return null;
        }

        if (depth == MaxDepth)
        {
            return Fail("The payload nests structs and lists deeper than 64 levels.");
        }

        _lists = isList ? _lists | (1UL << depth) : _lists & ~(1UL << depth);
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
