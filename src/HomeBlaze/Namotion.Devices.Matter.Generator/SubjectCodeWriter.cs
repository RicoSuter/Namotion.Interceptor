using System.Globalization;
using Namotion.Matter.Generator;
using Namotion.Matter.Generator.Model;

namespace Namotion.Devices.Matter.Generator;

/// <summary>Writes the cluster subjects of <c>Namotion.Devices.Matter.Clusters</c>.</summary>
public static class SubjectCodeWriter
{
    /// <summary>The namespace of the generated subjects.</summary>
    public const string Namespace = "Namotion.Devices.Matter.Clusters";

    private const string ClustersNamespace = "global::Namotion.Matter.Clusters.";

    /// <summary>Generates every file, keyed by file name, with "\n" line endings.</summary>
    /// <exception cref="InvalidDataException">An operation list names a cluster or command that does not exist.</exception>
    public static IReadOnlyDictionary<string, string> Generate(DataModelDefinition model, OperationLists operations)
    {
        var clusters = model.Clusters.Where(cluster => cluster.Id is not null).ToArray();
        Validate(clusters, operations);

        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var cluster in clusters)
        {
            files[$"{GetClassName(cluster)}.g.cs"] = WriteCluster(model.Version, cluster, operations);
        }

        files["MatterClusterFactory.g.cs"] = WriteFactory(model.Version, clusters);
        return files;
    }

    /// <summary>Gets the subject class name of a cluster.</summary>
    public static string GetClassName(ClusterDefinition cluster) => cluster.Name + "Cluster";

    /// <summary>Gets whether a command gets an <c>[Operation]</c>: it takes only fields the operation dialog can enter and answers with a status.</summary>
    public static bool IsOperation(ClusterDefinition cluster, CommandDefinition command, OperationLists operations)
        => !operations.Denied.Contains(cluster.Name) && !operations.Denied.Contains($"{cluster.Name}.{command.Name}") && command.ResponseName is null && HasFieldByFieldForm(command);

    /// <summary>Writes the file of one cluster subject.</summary>
    public static string WriteCluster(string version, ClusterDefinition cluster, OperationLists operations)
    {
        var className = GetClassName(cluster);
        var protocolClass = ClustersNamespace + cluster.Name;
        var writer = StartFile(version);
        var events = cluster.Events.Where(matterEvent => matterEvent.Payload is not null || matterEvent.Fields.Count == 0).ToArray();

        writer.Line($"/// <summary>The {cluster.Name} cluster ({Hex(cluster.Id!.Value)}) of an endpoint, with its attributes in specification units.</summary>");
        writer.Line("[InterceptorSubject]");
        var interfaces = string.Concat(events.Select(matterEvent => $", IObservable<{GetEventClassName(cluster, matterEvent)}>"));
        writer.Line($"public partial class {className} : MatterCluster{interfaces}");
        writer.Open();

        var attributes = cluster.Attributes;
        writer.Line("private static readonly uint[] AttributeIdList =");
        writer.Line("[");
        foreach (var attribute in attributes)
        {
            writer.Line($"    {Hex(attribute.Id)},");
        }

        writer.Line("];");
        writer.Line();

        foreach (var matterEvent in events)
        {
            writer.Line($"private Subject<{GetEventClassName(cluster, matterEvent)}>? _{LowerFirst(matterEvent.Name)}Events;");
            writer.Line();
        }

        writer.Line($"internal {className}(MatterNode node, ushort endpoint)");
        writer.Line("    : base(node, endpoint)");
        writer.Open();
        writer.Close();
        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line($"public override uint ClusterId => {protocolClass}.Id;");

        foreach (var attribute in attributes)
        {
            writer.Line();
            writer.Line($"/// <summary>{attribute.SpecificationName} ({Hex(attribute.Id)}), or null when not reported.</summary>");
            writer.Line($"public partial {SubjectTypes.GetTypeName(attribute.Type)}? {attribute.Name} {{ get; internal set; }}");
        }

        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line("protected override ReadOnlySpan<uint> GetAttributeIds() => AttributeIdList;");
        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line("protected override void ApplyAttribute(uint attributeId, MatterValue value)");
        writer.Open();
        writer.Line("switch (attributeId)");
        writer.Open();
        foreach (var attribute in attributes)
        {
            writer.Line($"case {Hex(attribute.Id)}:");
            writer.Line($"    {attribute.Name} = value.IsNull ? null : {SubjectTypes.GetReadExpression(attribute.Type, "value")};");
            writer.Line("    break;");
        }

        writer.Line("default:");
        writer.Line("    ApplyGlobalAttribute(attributeId, value);");
        writer.Line("    break;");
        writer.Close();
        writer.Close();

        WriteEvents(writer, cluster, events);

        foreach (var command in cluster.Commands.Where(command => command.IsRequest))
        {
            WriteCommand(writer, cluster, command, operations);
        }

        foreach (var attribute in attributes.Where(attribute => attribute.IsWritable))
        {
            WriteAttributeSetter(writer, attribute);
        }

        writer.Close();

        foreach (var matterEvent in events)
        {
            writer.Line();
            WriteEventClass(writer, cluster, matterEvent);
        }

        return writer.ToString();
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
            writer.Line($"IDisposable IObservable<{eventClass}>.Subscribe(IObserver<{eventClass}> observer)");
            writer.Line($"    => LazyInitializer.EnsureInitialized(ref _{LowerFirst(matterEvent.Name)}Events).Subscribe(observer);");
        }

        writer.Line();
        writer.Line("/// <inheritdoc />");
        writer.Line("protected override MatterEvent? ApplyEvent(MatterNodeEventReceivedEvent nodeEvent, DateTimeOffset timestamp)");
        writer.Open();
        writer.Line("switch (nodeEvent.Path.Event)");
        writer.Open();
        foreach (var matterEvent in events)
        {
            var eventClass = GetEventClassName(cluster, matterEvent);
            writer.Line($"case {Hex(matterEvent.Id)}:");
            writer.Open();
            writer.Line($"var matterEvent = new {eventClass}");
            writer.Line("{");
            writer.Line("    Timestamp = timestamp,");
            writer.Line("    DeviceId = DeviceId,");
            writer.Line("    EventNumber = nodeEvent.EventNumber,");
            writer.Line("    Priority = nodeEvent.Priority,");
            if (matterEvent.Payload is { } payload)
            {
                writer.Line($"    Data = {SubjectTypes.GetTypeName(payload)}.Read(nodeEvent.Data),");
            }

            writer.Line("};");
            writer.Line($"Volatile.Read(ref _{LowerFirst(matterEvent.Name)}Events)?.OnNext(matterEvent);");
            writer.Line("return matterEvent;");
            writer.Close();
        }

        writer.Line("default:");
        writer.Line("    return null;");
        writer.Close();
        writer.Close();
    }

    private static void WriteEventClass(CodeWriter writer, ClusterDefinition cluster, EventDefinition matterEvent)
    {
        writer.Line($"/// <summary>The {matterEvent.SpecificationName} event ({Hex(matterEvent.Id)}) of the {cluster.Name} cluster.</summary>");
        writer.Line($"public sealed record {GetEventClassName(cluster, matterEvent)} : MatterEvent");
        writer.Open();
        if (matterEvent.Payload is { } payload)
        {
            writer.Line("/// <summary>Gets the event fields.</summary>");
            writer.Line($"public required {SubjectTypes.GetTypeName(payload)} Data {{ get; init; }}");
        }

        writer.Close();
    }

    private static void WriteCommand(CodeWriter writer, ClusterDefinition cluster, CommandDefinition command, OperationLists operations)
    {
        if (HasFieldByFieldForm(command))
        {
            var fields = command.Fields.Where(IsSimple).ToArray();
            var parameters = string.Concat(fields.Select(field =>
                $"{SubjectTypes.GetParameterTypeName(field.Type)}{(field.IsNullable || field.IsOptional ? "?" : "")} {ParameterName(field.Name)}, "));
            var initializers = fields.Select(field => $"{field.Name} = {SubjectTypes.GetParameterConversion(field.Type, ParameterName(field.Name))}");
            var payload = command.Payload is null ? "null" : $"new {SubjectTypes.GetTypeName(command.Payload)} {{ {string.Join(", ", initializers)} }}";
            WriteCommandMethod(writer, cluster, command, parameters, payload, GetOperationAttribute(cluster, command, operations));
        }

        if (command.Fields.Any(field => !IsSimple(field)))
        {
            WriteCommandMethod(writer, cluster, command, $"{SubjectTypes.GetTypeName(command.Payload!)} request, ", "request", attribute: null);
        }
    }

    private static void WriteCommandMethod(CodeWriter writer, ClusterDefinition cluster, CommandDefinition command, string parameters, string payload, string? attribute)
    {
        var protocolClass = ClustersNamespace + cluster.Name;
        var responseType = GetResponseTypeName(cluster, command);
        writer.Line();
        writer.Line($"/// <summary>Invokes the {command.SpecificationName} command ({Hex(command.Id)}).</summary>");
        if (attribute is not null)
        {
            writer.Line(attribute);
        }

        var invoke = $"InvokeAsync({protocolClass}.Commands.{command.Name}, {protocolClass}.CommandNames.{command.Name}, {payload}, " +
                     $"isTimed: {(command.IsTimed ? "true" : "false")}, cancellationToken)";
        if (responseType is null)
        {
            writer.Line($"public Task {command.Name}Async({parameters}CancellationToken cancellationToken = default)");
            writer.Line($"    => {invoke};");
        }
        else
        {
            writer.Line($"public async Task<{responseType}> {command.Name}Async({parameters}CancellationToken cancellationToken = default)");
            writer.Line($"    => {responseType}.Read(await {invoke});");
        }
    }

    private static string? GetOperationAttribute(ClusterDefinition cluster, CommandDefinition command, OperationLists operations)
    {
        if (!IsOperation(cluster, command, operations))
        {
            return null;
        }

        return operations.ConfirmedCommands.Contains($"{cluster.Name}.{command.Name}") ? "[Operation(RequiresConfirmation = true)]" : "[Operation]";
    }

    private static string? GetResponseTypeName(ClusterDefinition cluster, CommandDefinition command)
    {
        var response = command.ResponseName is { } responseName
            ? cluster.Commands.Single(candidate => !candidate.IsRequest && candidate.Name == responseName)
            : null;
        return response?.Payload is { } payload ? SubjectTypes.GetTypeName(payload) : null;
    }

    private static void WriteAttributeSetter(CodeWriter writer, AttributeDefinition attribute)
    {
        var typeName = SubjectTypes.GetTypeName(attribute.Type) + (attribute.IsNullable ? "?" : "");
        writer.Line();
        writer.Line($"/// <summary>Writes the {attribute.SpecificationName} attribute ({Hex(attribute.Id)}); the new value arrives as an attribute update.</summary>");
        writer.Line($"public Task Set{attribute.Name}Async({typeName} value, CancellationToken cancellationToken = default)");
        writer.Line($"    => WriteAttributeAsync({Hex(attribute.Id)}, MatterPayload.Create(writer =>");
        writer.Line("    {");
        if (attribute.IsNullable)
        {
            writer.Line("        if (value is not { } item)");
            writer.Line("        {");
            writer.Line("            writer.WriteNull();");
            writer.Line("            return;");
            writer.Line("        }");
            writer.Line();
            foreach (var statement in GetWriteStatements(attribute.Type, "item"))
            {
                writer.Line("        " + statement);
            }
        }
        else
        {
            foreach (var statement in GetWriteStatements(attribute.Type, "value"))
            {
                writer.Line("        " + statement);
            }
        }

        writer.Line("    }), cancellationToken);");
    }

    private static IReadOnlyList<string> GetWriteStatements(TypeReference type, string value)
        => type is { Kind: TypeKind.List, EntryType.Kind: TypeKind.Struct }
            ? ["writer.WriteStartList();", $"foreach (var entry in {value})", "{", "    entry.Write(writer);", "}", "writer.WriteEndList();"]
            : MatterTypes.GetWriteStatements(type, value, "");

    private static string WriteFactory(string version, IReadOnlyList<ClusterDefinition> clusters)
    {
        var writer = StartFile(version);
        writer.Line("/// <summary>Creates the cluster subjects by cluster ID.</summary>");
        writer.Line("internal static class MatterClusterFactory");
        writer.Open();
        writer.Line("/// <summary>Creates the subject of a cluster, or returns null for a cluster without a generated subject.</summary>");
        writer.Line("public static MatterCluster? TryCreate(uint clusterId, MatterNode node, ushort endpoint) => clusterId switch");
        writer.Line("{");
        foreach (var cluster in clusters.OrderBy(cluster => cluster.Id))
        {
            writer.Line($"    {Hex(cluster.Id!.Value)} => new {GetClassName(cluster)}(node, endpoint),");
        }

        writer.Line("    _ => null");
        writer.Line("};");
        writer.Close();
        return writer.ToString();
    }

    /// <summary>
    /// Gets whether a command gets a method that takes its fields one by one: every mandatory field has a type the
    /// operation dialog can enter. An optional field of another type, such as the PIN code of a door lock command, is
    /// left out of that method and sent absent; the method that takes the payload class sets it.
    /// </summary>
    private static bool HasFieldByFieldForm(CommandDefinition command) => command.Fields.All(field => field.IsOptional || IsSimple(field));

    private static bool IsSimple(FieldDefinition field) => SubjectTypes.GetParameterTypeName(field.Type) is not null;

    private static string GetEventClassName(ClusterDefinition cluster, EventDefinition matterEvent) => cluster.Name + matterEvent.Name + "Event";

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

        foreach (var name in operations.ConfirmedCommands)
        {
            var (cluster, command) = FindRequestCommand(clusters, name);
            if (!IsOperation(cluster, command, operations))
            {
                throw new InvalidDataException($"The confirmed command '{name}' gets no [Operation].");
            }
        }
    }

    private static (ClusterDefinition Cluster, CommandDefinition Command) FindRequestCommand(IReadOnlyList<ClusterDefinition> clusters, string name)
    {
        var parts = name.Split('.');
        var cluster = clusters.FirstOrDefault(candidate => candidate.Name == parts[0]);
        var command = parts.Length == 2 ? cluster?.Commands.FirstOrDefault(candidate => candidate.IsRequest && candidate.Name == parts[1]) : null;
        return command is null
            ? throw new InvalidDataException($"The command '{name}' of an operation list does not exist.")
            : (cluster!, command);
    }

    private static CodeWriter StartFile(string version)
    {
        var writer = new CodeWriter();
        writer.Line("// <auto-generated>");
        writer.Line($"//     Generated by Namotion.Devices.Matter.Generator from the Matter {version} data model. Do not edit.");
        writer.Line("// </auto-generated>");
        writer.Line("#nullable enable");
        writer.Line();
        writer.Line("using System.Reactive.Subjects;");
        writer.Line("using HomeBlaze.Abstractions.Attributes;");
        writer.Line("using Namotion.Interceptor.Attributes;");
        writer.Line("using Namotion.Matter;");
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
        var parameter = LowerFirst(name);
        return Keywords.Contains(parameter) ? "@" + parameter : parameter;
    }

    private static string LowerFirst(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    private static string Hex(uint value) => "0x" + value.ToString(value > 0xFFFF ? "X8" : "X4", CultureInfo.InvariantCulture);
}
