using System.Text;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.Matter.Generator.States;
using Namotion.Matter.Generator;
using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Devices.Matter.Generator;

/// <summary>Writes the cluster subjects of <c>Namotion.Devices.Matter.Clusters</c>.</summary>
public static class SubjectCodeWriter
{
    /// <summary>The namespace of the generated subjects.</summary>
    public const string Namespace = "Namotion.Devices.Matter.Clusters";

    // The alias of the protocol class of the file's cluster. A subject property can carry the name of its cluster
    // (OnOffCluster.OnOff), which would hide the class Namotion.Matter.Clusters.OnOff in an expression.
    private const string DefinitionAlias = "Definition";

    private const string ClustersNamespace = "global::Namotion.Matter.Clusters";

    // Words that matter.js names write in Pascal case and titles write as acronyms or as their usual spelling.
    private static readonly Dictionary<string, string> Spellings = new(StringComparer.Ordinal)
    {
        ["Acl"] = "ACL", ["Av"] = "AV", ["Co"] = "CO", ["Co2"] = "CO2", ["Dst"] = "DST", ["Evse"] = "EVSE", ["Hepa"] = "HEPA",
        ["Icd"] = "ICD", ["Lan"] = "LAN", ["Ota"] = "OTA", ["Pin"] = "PIN", ["Pm1"] = "PM1", ["Pm10"] = "PM10", ["Pm25"] = "PM2.5", ["Rfid"] = "RFID",
        ["Rvc"] = "RVC", ["Tls"] = "TLS", ["Tvoc"] = "TVOC", ["Utc"] = "UTC", ["Uv"] = "UV", ["Vid"] = "VID", ["WebRtc"] = "WebRTC",
        ["WiFi"] = "Wi-Fi"
    };

    private static readonly HashSet<PrimitiveType> UnsignedPrimitives = [PrimitiveType.UInt8, PrimitiveType.UInt16, PrimitiveType.UInt32];

    // The primitives that convert implicitly to the parameter of a WriteAttributeAsync overload: ulong?, long?, bool? or string?.
    private static readonly HashSet<PrimitiveType> DirectPrimitives =
    [
        PrimitiveType.UInt64, PrimitiveType.Int8, PrimitiveType.Int16, PrimitiveType.Int32, PrimitiveType.Int64, PrimitiveType.Boolean, PrimitiveType.String
    ];

    /// <summary>Generates every file, keyed by file name, with "\n" line endings.</summary>
    /// <exception cref="InvalidDataException">An operation or state list names something that does not exist or contradicts the data model.</exception>
    public static IReadOnlyDictionary<string, string> Generate(DataModelDefinition model, OperationLists operations, StateLists states)
    {
        var clusters = model.Clusters.Where(cluster => cluster.Id is not null).ToArray();
        Validate(clusters, operations);
        var rules = new StateRules(clusters, states);

        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var cluster in clusters)
        {
            files[$"{GetClassName(cluster)}.g.cs"] = WriteCluster(model.Version, cluster, operations, rules);
        }

        files["MatterClusterFactory.g.cs"] = WriteFactory(model.Version, clusters);
        return files;
    }

    /// <summary>Gets the subject class name of a cluster.</summary>
    public static string GetClassName(ClusterDefinition cluster) => cluster.Name + "Cluster";

    /// <summary>Gets whether a command gets an <c>[Operation]</c>: it takes only fields the operation dialog can enter and answers with a status.</summary>
    public static bool IsOperation(ClusterDefinition cluster, CommandDefinition command, OperationLists operations)
        => !operations.Denied.Contains(cluster.Name) && !operations.Denied.Contains($"{cluster.Name}.{command.Name}") && command.ResponseName is null && SubjectTypes.HasFieldByFieldForm(command);

    /// <summary>
    /// Gets the title of a generated cluster or operation: the words of the specification name with all but the first
    /// in lower case, acronyms kept, such as <c>Move to level with on/off</c> for <c>MoveToLevelWithOnOff</c>,
    /// <c>Smoke CO alarm</c> for <c>SmokeCoAlarm</c> and <c>Wi-Fi network diagnostics</c> for <c>WiFiNetworkDiagnostics</c>.
    /// </summary>
    public static string GetTitle(string specificationName)
    {
        var words = MergeSpelledPairs(SplitWords(specificationName));
        var title = new StringBuilder();
        for (var index = 0; index < words.Count; index++)
        {
            var word = words[index];
            if (index > 0)
            {
                title.Append(words[index - 1] == "On" && word == "Off" ? '/' : ' ');
            }

            if (Spellings.TryGetValue(word, out var spelling))
            {
                title.Append(spelling);
            }
            else
            {
                var isAcronym = word.Length > 1 && word.All(character => !char.IsLower(character));
                title.Append(index == 0 || isAcronym ? word : word.ToLowerInvariant());
            }
        }

        return title.ToString();
    }

    /// <summary>Joins two adjacent words that <see cref="Spellings"/> spells as one, such as <c>Wi</c> and <c>Fi</c>.</summary>
    private static List<string> MergeSpelledPairs(List<string> words)
    {
        for (var index = words.Count - 2; index >= 0; index--)
        {
            var pair = words[index] + words[index + 1];
            if (Spellings.ContainsKey(pair))
            {
                words[index] = pair;
                words.RemoveAt(index + 1);
            }
        }

        return words;
    }

    /// <summary>Writes the file of one cluster subject.</summary>
    public static string WriteCluster(string version, ClusterDefinition cluster, OperationLists operations, StateRules rules)
    {
        var className = GetClassName(cluster);
        var events = cluster.Events.Where(matterEvent => matterEvent.Payload is not null || matterEvent.Fields.Count == 0).ToArray();
        var writer = StartFile(version, events.Length > 0, cluster.Name);

        var unitNote = cluster.Attributes.Any(attribute => rules.Units.GetConversion(cluster, attribute) is not null) ? " unless their summary names a HomeBlaze unit" : "";
        writer.Line($"/// <summary>The {cluster.Name} cluster ({CodeWriter.Hex(cluster.Id!.Value)}) of an endpoint, with its attributes in specification units{unitNote}.</summary>");
        writer.Line("[InterceptorSubject]");
        var interfaces = string.Concat(events.Select(matterEvent => $", IObservable<{GetEventClassName(cluster, matterEvent)}>"));
        writer.Line($"public partial class {className} : MatterCluster{interfaces}");
        writer.Open();
        writer.Line($"internal {className}(MatterNode node, ushort endpoint)");
        writer.Line("    : base(node, endpoint)");
        writer.Open();
        writer.Close();
        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line($"public override uint ClusterId => {DefinitionAlias}.Id;");
        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line($"public override string Title => {CodeWriter.Literal(GetTitle(cluster.SpecificationName))};");

        var attributes = cluster.Attributes;
        WriteAttributeProperties(writer, cluster, rules);
        WriteAttributeIds(writer, attributes);
        WriteApplyAttribute(writer, cluster, rules);
        WriteEvents(writer, cluster, events);

        foreach (var command in cluster.Commands.Where(command => command.IsRequest))
        {
            WriteCommand(writer, cluster, command, operations, rules);
        }

        foreach (var attribute in attributes.Where(attribute => attribute.IsWritable))
        {
            WriteAttributeSetter(writer, cluster, attribute, rules.Units.GetConversion(cluster, attribute));
        }

        writer.Close();

        foreach (var matterEvent in events)
        {
            writer.Line();
            WriteEventClass(writer, cluster, matterEvent);
        }

        return writer.ToString();
    }

    private static void WriteAttributeProperties(CodeWriter writer, ClusterDefinition cluster, StateRules rules)
    {
        foreach (var attribute in cluster.Attributes)
        {
            var unit = rules.Units.GetConversion(cluster, attribute);
            var unitText = unit switch
            {
                null => "",
                { Unit: StateUnit.Default } => " as a value without unit",
                _ => $" in the HomeBlaze unit {unit.Unit}"
            };
            writer.Line();
            writer.Line($"/// <summary>{attribute.SpecificationName} ({CodeWriter.Hex(attribute.Id)}){unitText}, or null when not reported.</summary>");
            if (rules.Classify(cluster, attribute) is { } state)
            {
                writer.Line(GetStateAttribute(state));
            }

            var typeName = unit is { IsDecimal: true } ? "decimal" : GetTypeName(attribute.Type, cluster);
            writer.Line($"public partial {typeName}? {attribute.Name} {{ get; internal set; }}");
        }
    }

    private static string GetStateAttribute(StateInfo state)
    {
        var arguments = new List<string>();
        if (state.Unit is { Unit: not StateUnit.Default } unit)
        {
            arguments.Add($"Unit = StateUnit.{unit.Unit}");
        }

        if (state.IsDiscrete)
        {
            arguments.Add("IsDiscrete = true");
        }

        if (state.IsCumulative)
        {
            arguments.Add("IsCumulative = true");
        }

        if (!state.IsHistorized)
        {
            arguments.Add("IsHistorized = false");
        }

        return arguments.Count == 0 ? "[State]" : $"[State({string.Join(", ", arguments)})]";
    }

    private static void WriteAttributeIds(CodeWriter writer, IReadOnlyList<AttributeDefinition> attributes)
    {
        writer.Line();
        writer.Line("/// <inheritdoc />");
        if (attributes.Count == 0)
        {
            writer.Line("internal override ReadOnlySpan<uint> GetAttributeIds() => [];");
            return;
        }

        writer.Line("internal override ReadOnlySpan<uint> GetAttributeIds() =>");
        writer.Line("[");
        for (var index = 0; index < attributes.Count; index++)
        {
            writer.Line($"    {CodeWriter.Hex(attributes[index].Id)}{(index < attributes.Count - 1 ? "," : "")}");
        }

        writer.Line("];");
    }

    private static void WriteApplyAttribute(CodeWriter writer, ClusterDefinition cluster, StateRules rules)
    {
        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line("internal override void ApplyAttribute(uint attributeId, MatterValue value)");
        writer.Open();
        writer.Line("switch (attributeId)");
        writer.Open();
        foreach (var attribute in cluster.Attributes)
        {
            writer.Line($"case {CodeWriter.Hex(attribute.Id)}:");
            var read = MatterTypes.GetReadExpression(attribute.Type, "value", "", owner => QualifyOwner(owner, cluster));
            writer.Line($"    {attribute.Name} = value.IsNull ? null : {rules.Units.GetConversion(cluster, attribute)?.GetReadExpression(read) ?? read};");
            writer.Line("    break;");
        }

        writer.Line("default:");
        writer.Line("    ApplyGlobalAttribute(attributeId, value);");
        writer.Line("    break;");
        writer.Close();
        writer.Close();
    }

    private static void WriteEvents(CodeWriter writer, ClusterDefinition cluster, IReadOnlyList<EventDefinition> events)
    {
        if (events.Count == 0)
        {
            return;
        }

        foreach (var matterEvent in events)
        {
            var eventClass = GetEventClassName(cluster, matterEvent);
            writer.Line();
            writer.Line($"IDisposable IObservable<{eventClass}>.Subscribe(IObserver<{eventClass}> observer) => Events.OfType<{eventClass}>().Subscribe(observer);");
        }

        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line("private protected override MatterEvent? CreateEvent(MatterNodeEventReceivedEvent nodeEvent, DateTimeOffset timestamp) => nodeEvent.Path.Event switch");
        writer.Line("{");
        foreach (var matterEvent in events)
        {
            writer.Line($"    {CodeWriter.Hex(matterEvent.Id)} => new {GetEventClassName(cluster, matterEvent)}");
            writer.Line("    {");
            var separator = matterEvent.Payload is null ? "" : ",";
            writer.Line($"        Timestamp = timestamp, DeviceId = DeviceId, EventNumber = nodeEvent.EventNumber, Priority = nodeEvent.Priority{separator}");
            if (matterEvent.Payload is { } payload)
            {
                writer.Line($"        Data = {GetTypeName(payload, cluster)}.Read(nodeEvent.Data)");
            }

            writer.Line("    },");
        }

        writer.Line("    _ => null");
        writer.Line("};");
    }

    private static void WriteEventClass(CodeWriter writer, ClusterDefinition cluster, EventDefinition matterEvent)
    {
        writer.Line($"/// <summary>The {matterEvent.SpecificationName} event ({CodeWriter.Hex(matterEvent.Id)}) of the {cluster.Name} cluster.</summary>");
        writer.Line($"public sealed record {GetEventClassName(cluster, matterEvent)} : MatterEvent");
        writer.Open();
        if (matterEvent.Payload is { } payload)
        {
            writer.Line("/// <summary>Gets the event fields.</summary>");
            writer.Line($"public required {GetTypeName(payload, cluster)} Data {{ get; init; }}");
        }

        writer.Close();
    }

    private static void WriteCommand(CodeWriter writer, ClusterDefinition cluster, CommandDefinition command, OperationLists operations, StateRules rules)
    {
        if (SubjectTypes.HasFieldByFieldForm(command))
        {
            var fields = command.Fields.Where(SubjectTypes.IsSimple).ToArray();
            var names = GetParameterNames(fields);
            var units = fields.ToDictionary(field => field, field => rules.Units.GetConversion(cluster, command, field));
            var optionalBitmaps = fields.Where(field => operations.OptionalBitmaps.Any(entry => Matches(entry, cluster, command, field))).ToHashSet();
            var absentWhenNull = fields
                .Where(field => IsAbsentWhenNull(field) && !operations.NullSentAsNull.Any(entry => Matches(entry, cluster, command, field)))
                .ToHashSet();
            var parameters = string.Concat(fields.Select(field =>
                $"{GetParameterAttribute(units[field])}{GetParameterTypeName(cluster, field, units[field])}{(field.IsNullable || field.IsOptional || optionalBitmaps.Contains(field) ? "?" : "")} {names[field]}, "));
            var initializers = fields.Select(field =>
                $"{field.Name} = {GetFieldInitializer(cluster, field, names[field], optionalBitmaps.Contains(field), absentWhenNull.Contains(field), units[field])}");
            var payload = command.Payload is null ? "null" : $"new {GetTypeName(command.Payload, cluster)} {{ {string.Join(", ", initializers)} }}";
            var checks = fields.Select(field => GetWireCheck(field, names[field], optionalBitmaps.Contains(field))).OfType<string>().ToArray();
            string?[] annotations = [GetRemarks(fields, names, absentWhenNull) is { } remarks ? $"/// <remarks>{remarks}</remarks>" : null, GetOperationAttribute(cluster, command, operations)];
            WriteCommandMethod(writer, cluster, command, parameters, payload, annotations.OfType<string>().ToArray(), checks);
        }

        if (command.Fields.Any(field => !SubjectTypes.IsSimple(field) || field is { IsOptional: true, IsNullable: true }))
        {
            WriteCommandMethod(writer, cluster, command, $"{GetTypeName(command.Payload!, cluster)} request, ", "request", annotations: [], checks: []);
        }
    }

    /// <summary>
    /// Gets the parameter names of the fields. A duration named with a <c>Seconds</c> suffix, such as <c>DurationSeconds</c>,
    /// drops it, because the parameter is a <see cref="TimeSpan"/>, unless that name is taken by another field.
    /// </summary>
    private static Dictionary<FieldDefinition, string> GetParameterNames(IReadOnlyList<FieldDefinition> fields)
    {
        const string suffix = "Seconds";
        var names = fields.ToDictionary(field => field, field => ParameterName(field.Name));
        foreach (var field in fields)
        {
            if (SubjectTypes.GetParameterTypeName(field.Type, static owner => owner) == "TimeSpan" &&
                field.Name.Length > suffix.Length && field.Name.EndsWith(suffix, StringComparison.Ordinal))
            {
                var shortName = ParameterName(field.Name[..^suffix.Length]);
                if (!names.Values.Contains(shortName))
                {
                    names[field] = shortName;
                }
            }
        }

        return names;
    }

    private static string GetParameterAttribute(UnitConversion? unit)
        => unit is null || unit.Unit == StateUnit.Default ? "" : $"[OperationParameter(Unit = StateUnit.{unit.Unit})] ";

    /// <summary>Gets the parameter type of a field: <see cref="decimal"/> in the HomeBlaze unit for a converted field.</summary>
    private static string? GetParameterTypeName(ClusterDefinition cluster, FieldDefinition field, UnitConversion? unit)
        => unit is { IsDecimal: true } ? "decimal" : SubjectTypes.GetParameterTypeName(field.Type, owner => QualifyOwner(owner, cluster));

    /// <summary>Gets the expression that sets a field of the payload from its parameter.</summary>
    private static string GetFieldInitializer(
        ClusterDefinition cluster, FieldDefinition field, string parameter, bool isOptionalBitmap, bool isAbsentWhenNull, UnitConversion? unit)
    {
        var wireType = GetTypeName(field.Type, cluster);
        // ToWire returns a long, so only a narrower field type needs a cast.
        var castType = field.IsNullable || field.IsOptional ? wireType + "?" : wireType;
        var cast = field.Type.Primitive == PrimitiveType.Int64 ? "" : $"({castType})";
        var conversion = unit is { IsDecimal: true } ? cast + GetToWire(unit, wireType, parameter) : SubjectTypes.GetParameterConversion(field.Type, parameter);
        if (isOptionalBitmap)
        {
            return conversion + " ?? 0";
        }

        return isAbsentWhenNull ? $"{parameter} is null ? Optional<{GetTypeName(field.Type, cluster)}?>.Absent : {conversion}" : conversion;
    }

    /// <summary>
    /// Gets the statement that converts a time or duration parameter to its wire count before the request is built, so a
    /// value out of range or with a fraction of the unit throws naming the parameter, or null for another field.
    /// </summary>
    private static string? GetWireCheck(FieldDefinition field, string parameter, bool isOptionalBitmap)
    {
        var name = parameter.TrimStart('@');
        if (field.IsNullable || field.IsOptional || isOptionalBitmap)
        {
            var conversion = SubjectTypes.GetWireConversion(field.Type, name + "Value", parameter);
            return conversion is null ? null : $"_ = {parameter} is {{ }} {name}Value ? {conversion} : 0;";
        }

        return SubjectTypes.GetWireConversion(field.Type, parameter, parameter) is { } check ? $"_ = {check};" : null;
    }

    /// <summary>
    /// Gets the remarks that say which null parameters leave their field out and which send a null, or null when no
    /// parameter is of a field that is both optional and nullable.
    /// </summary>
    private static string? GetRemarks(IReadOnlyList<FieldDefinition> fields, Dictionary<FieldDefinition, string> names, HashSet<FieldDefinition> absentWhenNull)
    {
        var absent = fields.Where(absentWhenNull.Contains).Select(field => names[field]).ToArray();
        var sentAsNull = fields.Where(field => field is { IsOptional: true, IsNullable: true } && !absentWhenNull.Contains(field)).Select(field => names[field]).ToArray();
        var parts = new List<string>();
        if (absent.Length > 0)
        {
            parts.Add($"a null {JoinParameters(absent)} leaves the {(absent.Length == 1 ? "field" : "fields")} out");
        }

        if (sentAsNull.Length > 0)
        {
            parts.Add($"a null {JoinParameters(sentAsNull)} is sent as null");
        }

        if (parts.Count == 0)
        {
            return null;
        }

        var text = string.Join(", ", parts) + "; the overload that takes the request sets each field absent or null explicitly.";
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static string JoinParameters(IReadOnlyList<string> parameters)
    {
        var references = parameters.Select(parameter => $"<paramref name=\"{parameter.TrimStart('@')}\"/>").ToArray();
        return references.Length == 1 ? references[0] : $"{string.Join(", ", references[..^1])} or {references[^1]}";
    }

    /// <summary>
    /// Gets whether the null parameter of a field that is both optional and nullable leaves the field out: the operation
    /// dialog sends null for an input left empty, which means "not given" for a field a client may leave out. A field
    /// the specification requires where its condition holds (mandatory conformance with a condition) sends the null, as
    /// does a field <see cref="OperationLists.NullSentAsNull"/> names.
    /// </summary>
    private static bool IsAbsentWhenNull(FieldDefinition field)
        => field is { IsOptional: true, IsNullable: true } && field.Conformance.Kind != ConformanceKind.Mandatory;

    /// <summary>Writes a command method; <paramref name="annotations"/> are the lines between its summary and its signature.</summary>
    private static void WriteCommandMethod(
        CodeWriter writer, ClusterDefinition cluster, CommandDefinition command, string parameters, string payload, IReadOnlyList<string> annotations,
        IReadOnlyList<string> checks)
    {
        var responseType = GetResponseTypeName(cluster, command);
        writer.Line();
        writer.Line($"/// <summary>Invokes the {command.SpecificationName} command ({CodeWriter.Hex(command.Id)}).</summary>");
        foreach (var annotation in annotations)
        {
            writer.Line(annotation);
        }

        var invoke = $"InvokeAsync({DefinitionAlias}.Commands.{command.Name}, {DefinitionAlias}.CommandNames.{command.Name}, {payload}, " +
                     $"cancellationToken{(command.IsTimed ? ", isTimed: true" : "")})";
        var signature = responseType is null
            ? $"public Task {command.Name}Async({parameters}CancellationToken cancellationToken = default)"
            : $"public async Task<{responseType}> {command.Name}Async({parameters}CancellationToken cancellationToken = default)";
        var result = responseType is null ? invoke : $"{responseType}.Read(await {invoke})";
        writer.Line(signature);
        if (checks.Count == 0)
        {
            writer.Line($"    => {result};");
            return;
        }

        writer.Open();
        foreach (var check in checks)
        {
            writer.Line(check);
        }

        writer.Line($"return {result};");
        writer.Close();
    }

    private static string? GetOperationAttribute(ClusterDefinition cluster, CommandDefinition command, OperationLists operations)
    {
        if (!IsOperation(cluster, command, operations))
        {
            return null;
        }

        var confirmation = RequiresConfirmation(cluster, command, operations) ? ", RequiresConfirmation = true" : "";
        return $"[Operation(Title = {CodeWriter.Literal(GetTitle(command.SpecificationName))}{confirmation})]";
    }

    /// <summary>Gets whether the <c>[Operation]</c> of a command requires confirmation: a timed command unless exempt, or a confirmed command.</summary>
    private static bool RequiresConfirmation(ClusterDefinition cluster, CommandDefinition command, OperationLists operations)
    {
        var name = $"{cluster.Name}.{command.Name}";
        return command.IsTimed ? !operations.UnconfirmedTimedCommands.Contains(name) : operations.ConfirmedCommands.Contains(name);
    }

    private static string? GetResponseTypeName(ClusterDefinition cluster, CommandDefinition command)
    {
        var response = command.ResponseName is { } responseName
            ? cluster.Commands.Single(candidate => !candidate.IsRequest && candidate.Name == responseName)
            : null;
        return response?.Payload is { } payload ? GetTypeName(payload, cluster) : null;
    }

    private static void WriteAttributeSetter(CodeWriter writer, ClusterDefinition cluster, AttributeDefinition attribute, UnitConversion? unit)
    {
        var type = attribute.Type;
        writer.Line();
        writer.Line($"/// <summary>Writes the {attribute.SpecificationName} attribute ({CodeWriter.Hex(attribute.Id)}); the new value arrives as an attribute update.</summary>");
        if (unit is { IsDecimal: true })
        {
            WriteConvertedAttributeSetter(writer, cluster, attribute, unit);
            return;
        }

        writer.Line($"public Task Set{attribute.Name}Async({GetTypeName(type, cluster)}{(attribute.IsNullable ? "?" : "")} value, CancellationToken cancellationToken = default)");
        var id = CodeWriter.Hex(attribute.Id);
        if (GetOverloadArgument(type, attribute.IsNullable) is { } argument)
        {
            writer.Line($"    => WriteAttributeAsync({id}, {argument}, cancellationToken);");
            return;
        }

        var statements = GetWriteStatements(type, attribute.IsNullable ? "item" : "value");
        if (!attribute.IsNullable && statements.Count == 1)
        {
            writer.Line($"    => WriteAttributeAsync({id}, MatterPayload.Create(writer => {statements[0].TrimEnd(';')}), cancellationToken);");
            return;
        }

        writer.Line($"    => WriteAttributeAsync({id}, MatterPayload.Create(writer =>");
        writer.Line("    {");
        if (attribute.IsNullable)
        {
            writer.Line("        if (value is not { } item)");
            writer.Line("        {");
            writer.Line("            writer.WriteNull();");
            writer.Line("            return;");
            writer.Line("        }");
            writer.Line();
        }

        foreach (var statement in statements)
        {
            writer.Line("        " + statement);
        }

        writer.Line("    }), cancellationToken);");
    }

    /// <summary>Writes the setter of an attribute whose property is a decimal in a HomeBlaze unit; it takes the value in that unit.</summary>
    private static void WriteConvertedAttributeSetter(CodeWriter writer, ClusterDefinition cluster, AttributeDefinition attribute, UnitConversion unit)
    {
        // The cast selects the unsigned overload, as in GetOverloadArgument.
        var cast = UnsignedPrimitives.Contains(attribute.Type.Primitive) ? "(ulong?)" : "";
        writer.Line("/// <exception cref=\"ArgumentOutOfRangeException\">The value is outside the range of the wire type.</exception>");
        writer.Line($"/// <exception cref=\"ArgumentException\">The value is not a multiple of {unit.Step}.</exception>");
        writer.Line($"public Task Set{attribute.Name}Async(decimal{(attribute.IsNullable ? "?" : "")} value, CancellationToken cancellationToken = default)");
        writer.Line($"    => WriteAttributeAsync({CodeWriter.Hex(attribute.Id)}, {cast}{GetToWire(unit, GetTypeName(attribute.Type, cluster), "value")}, cancellationToken);");
    }

    /// <summary>
    /// Gets the call that converts a value in the HomeBlaze unit to its wire value of the C# type <paramref name="wireType"/>,
    /// throwing for a value outside the type's range or off its step.
    /// </summary>
    private static string GetToWire(UnitConversion unit, string wireType, string parameter)
        => $"MatterUnits.ToWire({parameter}, {unit.Divisor}, {wireType}.MinValue, {wireType}.MaxValue, nameof({parameter}))";

    /// <summary>
    /// Gets the argument for a <c>WriteAttributeAsync</c> overload of the base class that takes the value itself, or
    /// null when the value needs a payload.
    /// </summary>
    private static string? GetOverloadArgument(TypeReference type, bool isNullable) => type.Kind switch
    {
        // The cast selects the unsigned overload, which the implicit conversion to long? would otherwise win.
        TypeKind.Enum or TypeKind.Bitmap => "(ulong?)value",
        TypeKind.Primitive when UnsignedPrimitives.Contains(type.Primitive) => "(ulong?)value",
        TypeKind.Primitive when DirectPrimitives.Contains(type.Primitive) => "value",
        TypeKind.Struct when !isNullable => "value",
        _ => null
    };

    private static IReadOnlyList<string> GetWriteStatements(TypeReference type, string value)
        => type is { Kind: TypeKind.List, EntryType.Kind: TypeKind.Struct }
            ? ["writer.WriteStartList();", $"foreach (var entry in {value})", "{", "    entry.Write(writer);", "}", "writer.WriteEndList();"]
            : MatterTypes.GetWriteStatements(type, value, "");

    private static string WriteFactory(string version, IReadOnlyList<ClusterDefinition> clusters)
    {
        var writer = StartFile(version, hasEvents: false, clusterName: null);
        writer.Line("/// <summary>Creates the cluster subjects by cluster ID.</summary>");
        writer.Line("internal static class MatterClusterFactory");
        writer.Open();
        writer.Line("/// <summary>Creates the subject of a cluster, or returns null for a cluster without a generated subject.</summary>");
        writer.Line("public static MatterCluster? TryCreate(uint clusterId, MatterNode node, ushort endpoint) => clusterId switch");
        writer.Line("{");
        foreach (var cluster in clusters.OrderBy(cluster => cluster.Id))
        {
            writer.Line($"    {CodeWriter.Hex(cluster.Id!.Value)} => new {GetClassName(cluster)}(node, endpoint),");
        }

        writer.Line("    _ => null");
        writer.Line("};");
        writer.Close();
        return writer.ToString();
    }

    private static string GetEventClassName(ClusterDefinition cluster, EventDefinition matterEvent) => cluster.Name + matterEvent.Name + "Event";

    private static string GetTypeName(TypeReference type, ClusterDefinition cluster) => MatterTypes.GetTypeName(type, "", owner => QualifyOwner(owner, cluster));

    /// <summary>Names the class that declares a type: the alias for the file's cluster, the full name for another class.</summary>
    private static string QualifyOwner(string owner, ClusterDefinition cluster) => owner == cluster.Name ? DefinitionAlias : $"{ClustersNamespace}.{owner}";

    private static void Validate(IReadOnlyList<ClusterDefinition> clusters, OperationLists operations)
    {
        foreach (var name in operations.Denied.Where(name => !name.Contains('.')))
        {
            _ = clusters.FirstOrDefault(cluster => cluster.Name == name)
                ?? throw new InvalidDataException($"The denied cluster '{name}' does not exist.");
        }

        foreach (var name in operations.Denied.Where(name => name.Contains('.')))
        {
            _ = FindRequestCommand(clusters, name);
        }

        ValidateConfirmationLists(clusters, operations);

        foreach (var name in operations.OptionalBitmaps)
        {
            ValidateOptionalBitmap(clusters, operations, name);
        }

        foreach (var name in operations.NullSentAsNull)
        {
            ValidateNullSentAsNull(clusters, name);
        }
    }

    private static void ValidateNullSentAsNull(IReadOnlyList<ClusterDefinition> clusters, string entry)
    {
        var matches = clusters
            .SelectMany(cluster => cluster.Commands.Where(command => command.IsRequest).SelectMany(command =>
                command.Fields.Where(field => Matches(entry, cluster, command, field)).Select(field => (Cluster: cluster, Command: command, Field: field))))
            .ToArray();
        if (matches.Length == 0)
        {
            throw new InvalidDataException($"The null-sent-as-null field '{entry}' matches no command field.");
        }

        foreach (var (cluster, command, field) in matches)
        {
            if (!IsAbsentWhenNull(field) || !SubjectTypes.IsSimple(field) || !SubjectTypes.HasFieldByFieldForm(command))
            {
                throw new InvalidDataException(
                    $"The null-sent-as-null field '{entry}' matches {cluster.Name}.{command.Name}.{field.Name}, which is not an optional and nullable parameter whose null leaves the field out.");
            }
        }
    }

    private static void ValidateConfirmationLists(IReadOnlyList<ClusterDefinition> clusters, OperationLists operations)
    {
        foreach (var name in operations.ConfirmedCommands)
        {
            var (cluster, command) = FindRequestCommand(clusters, name);
            if (!IsOperation(cluster, command, operations))
            {
                throw new InvalidDataException($"The confirmed command '{name}' gets no [Operation].");
            }

            if (command.IsTimed)
            {
                throw new InvalidDataException($"The confirmed command '{name}' is timed, which requires confirmation without the entry.");
            }
        }

        foreach (var name in operations.UnconfirmedTimedCommands)
        {
            var (cluster, command) = FindRequestCommand(clusters, name);
            if (!command.IsTimed || !IsOperation(cluster, command, operations))
            {
                throw new InvalidDataException($"The unconfirmed timed command '{name}' is not a timed command that gets an [Operation].");
            }
        }
    }

    private static void ValidateOptionalBitmap(IReadOnlyList<ClusterDefinition> clusters, OperationLists operations, string entry)
    {
        var matches = clusters
            .SelectMany(cluster => cluster.Commands.Where(command => command.IsRequest).SelectMany(command =>
                command.Fields.Where(field => Matches(entry, cluster, command, field)).Select(field => (Cluster: cluster, Command: command, Field: field))))
            .ToArray();
        if (matches.Length == 0)
        {
            throw new InvalidDataException($"The optional bitmap '{entry}' matches no command field.");
        }

        foreach (var (cluster, command, field) in matches)
        {
            if (field is not { Type.Kind: TypeKind.Bitmap, IsNullable: false, IsOptional: false } || !IsOperation(cluster, command, operations))
            {
                throw new InvalidDataException(
                    $"The optional bitmap '{entry}' matches {cluster.Name}.{command.Name}.{field.Name}, which is not a mandatory bitmap field of a command that gets an [Operation].");
            }
        }
    }

    /// <summary>Gets whether an entry of the optional bitmaps names a field: by its name alone, or as <c>Cluster.Command.Field</c>.</summary>
    private static bool Matches(string entry, ClusterDefinition cluster, CommandDefinition command, FieldDefinition field)
        => entry.Contains('.') ? entry == $"{cluster.Name}.{command.Name}.{field.Name}" : entry == field.Name;

    private static (ClusterDefinition Cluster, CommandDefinition Command) FindRequestCommand(IReadOnlyList<ClusterDefinition> clusters, string name)
    {
        var parts = name.Split('.');
        var cluster = clusters.FirstOrDefault(candidate => candidate.Name == parts[0]);
        var command = parts.Length == 2 ? cluster?.Commands.FirstOrDefault(candidate => candidate.IsRequest && candidate.Name == parts[1]) : null;
        return command is null
            ? throw new InvalidDataException($"The command '{name}' of an operation list does not exist.")
            : (cluster!, command);
    }

    private static CodeWriter StartFile(string version, bool hasEvents, string? clusterName)
    {
        var writer = new CodeWriter();
        writer.Header("Namotion.Devices.Matter.Generator", version);
        if (clusterName is not null)
        {
            writer.Line("using HomeBlaze.Abstractions.Attributes;");
            writer.Line("using Namotion.Interceptor.Attributes;");
            if (hasEvents)
            {
                writer.Line("using Namotion.Matter.Events;");
            }

            writer.Line("using Namotion.Matter.Values;");
            writer.Line($"using {DefinitionAlias} = {ClustersNamespace}.{clusterName};");
        }

        writer.Line();
        writer.Line($"namespace {Namespace};");
        writer.Line();
        return writer;
    }

    private static readonly HashSet<string> Keywords =
    [
        "abstract", "base", "bool", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal",
        "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed",
        "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long",
        "namespace", "new", "null", "object", "operator", "out", "override", "params", "private", "protected", "public",
        "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string", "struct",
        "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using",
        "virtual", "void", "volatile", "while"
    ];

    private static string ParameterName(string name)
    {
        var parameter = MatterNames.ToPropertyName(name);
        return Keywords.Contains(parameter) ? "@" + parameter : parameter;
    }

    /// <summary>Splits a PascalCase name into words; a run of capitals is one word, such as <c>UTC</c> in <c>SetUTCTime</c>.</summary>
    private static List<string> SplitWords(string name)
    {
        var words = new List<string>();
        var start = 0;
        for (var index = 1; index < name.Length; index++)
        {
            var isUpper = char.IsUpper(name[index]);
            var startsWord = isUpper && (!char.IsUpper(name[index - 1]) || (index + 1 < name.Length && char.IsLower(name[index + 1])));
            if (startsWord)
            {
                words.Add(name[start..index]);
                start = index;
            }
        }

        words.Add(name[start..]);
        return words;
    }
}
