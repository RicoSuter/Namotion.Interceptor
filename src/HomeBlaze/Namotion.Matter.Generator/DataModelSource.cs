using System.Text.Json;

namespace Namotion.Matter.Generator;

/// <summary>The data model to load: the JSON export of matter.js's model (<c>export-model.mjs</c>).</summary>
/// <param name="Model">The root of the export.</param>
public sealed record DataModelSource(JsonElement Model)
{
    /// <summary>Gets the specification version the model describes, such as <c>1.6.1</c>.</summary>
    public string Version => GetText("specification");

    /// <summary>Gets the version of the <c>@matter/model</c> package the export was made from, such as <c>0.18.1</c>.</summary>
    public string ModelVersion => GetText("modelVersion");

    /// <summary>Parses an export.</summary>
    public static DataModelSource Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return new DataModelSource(document.RootElement.Clone());
    }

    /// <summary>Parses an export.</summary>
    public static DataModelSource Parse(Stream json)
    {
        using var document = JsonDocument.Parse(json);
        return new DataModelSource(document.RootElement.Clone());
    }

    private string GetText(string name) => Model.TryGetProperty(name, out var value) ? value.GetString()! : "unknown";
}
