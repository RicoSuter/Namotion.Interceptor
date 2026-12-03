using System.Text.Json;

namespace Namotion.Matter.Server;

/// <summary>Writes values in the matterjs-server JSON form, where struct fields are keyed by name.</summary>
internal sealed class JsonMatterValueWriter : IMatterValueWriter
{
    private readonly Utf8JsonWriter _writer;
    private readonly int _depth;
    private bool _hasValue;

    // Once set, writes are dropped: Utf8JsonWriter would close the enclosing object, or fail with InvalidOperationException.
    private string? _mistake;

    private JsonMatterValueWriter(Utf8JsonWriter writer)
    {
        _writer = writer;
        _depth = writer.CurrentDepth;
    }

    /// <summary>Writes a property with a payload as its value; a null payload is written as an empty struct.</summary>
    /// <exception cref="ArgumentException">The payload wrote no value or more than one, left a struct or list open, or closed one it did not open.</exception>
    public static void WriteProperty(Utf8JsonWriter writer, string propertyName, IMatterPayload? payload)
    {
        writer.WritePropertyName(propertyName);
        WriteValue(writer, payload ?? MatterPayload.Empty);
    }

    /// <summary>Writes a payload as the next value.</summary>
    /// <exception cref="ArgumentException">The payload wrote no value or more than one, left a struct or list open, or closed one it did not open.</exception>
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

    public void WriteNull()
    {
        if (CanWriteValue())
        {
            _writer.WriteNullValue();
        }
    }

    public void WriteBoolean(bool value)
    {
        if (CanWriteValue())
        {
            _writer.WriteBooleanValue(value);
        }
    }

    public void WriteInt64(long value)
    {
        if (CanWriteValue())
        {
            _writer.WriteNumberValue(value);
        }
    }

    public void WriteUInt64(ulong value)
    {
        if (CanWriteValue())
        {
            _writer.WriteNumberValue(value);
        }
    }

    public void WriteDouble(double value)
    {
        if (CanWriteValue())
        {
            _writer.WriteNumberValue(value);
        }
    }

    public void WriteString(string value)
    {
        if (CanWriteValue())
        {
            _writer.WriteStringValue(value);
        }
    }

    public void WriteBytes(ReadOnlySpan<byte> value)
    {
        if (CanWriteValue())
        {
            _writer.WriteBase64StringValue(value);
        }
    }

    public void WriteStartStruct()
    {
        if (CanWriteValue())
        {
            _writer.WriteStartObject();
        }
    }

    public void WriteEndStruct()
    {
        if (CanClose())
        {
            _writer.WriteEndObject();
        }
    }

    public void WriteStartList()
    {
        if (CanWriteValue())
        {
            _writer.WriteStartArray();
        }
    }

    public void WriteEndList()
    {
        if (CanClose())
        {
            _writer.WriteEndArray();
        }
    }

    public void WriteFieldName(uint tag, string name)
    {
        if (_mistake is null)
        {
            _writer.WritePropertyName(name);
        }
    }

    private bool CanWriteValue()
    {
        if (_mistake is not null)
        {
            return false;
        }

        if (_writer.CurrentDepth == _depth)
        {
            if (_hasValue)
            {
                _mistake = "The payload wrote more than one value.";
                return false;
            }

            _hasValue = true;
        }

        return true;
    }

    private bool CanClose()
    {
        if (_mistake is null && _writer.CurrentDepth == _depth)
        {
            _mistake = "The payload closed a struct or list it did not open.";
        }

        return _mistake is null;
    }
}
