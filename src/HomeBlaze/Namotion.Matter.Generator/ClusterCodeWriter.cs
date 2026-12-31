using System.Globalization;
using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Matter.Generator;

/// <summary>Writes the C# files of the Matter protocol types in <c>Namotion.Matter.Clusters</c>.</summary>
public static class ClusterCodeWriter
{
    /// <summary>The namespace of the generated types.</summary>
    public const string Namespace = "Namotion.Matter.Clusters";

    /// <summary>Generates every file, keyed by file name, with "\n" line endings.</summary>
    public static IReadOnlyDictionary<string, string> Generate(DataModelDefinition model)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var cluster in model.Clusters.Append(model.Globals))
        {
            files[$"{cluster.Name}.g.cs"] = WriteClass(model.Version, cluster);
        }

        files["DeviceTypes.g.cs"] = WriteDeviceTypes(model);
        return files;
    }

    /// <summary>Writes the file of one generated class.</summary>
    public static string WriteClass(string version, ClusterDefinition cluster)
    {
        var writer = StartFile(version, usesValues: true);
        writer.Summary(GetClassSummary(cluster));
        writer.Line($"public static class {cluster.Name}");
        writer.Open();
        var isFirst = true;
        if (cluster.Id is { } id)
        {
            writer.Summary("The cluster ID.");
            writer.Line($"public const uint Id = {CodeWriter.Hex(id)};");
            writer.Line();
            writer.Summary("The cluster revision this class is generated from.");
            writer.Line($"public const ushort Revision = {cluster.Revision.ToString(CultureInfo.InvariantCulture)};");
            isFirst = false;
        }

        WriteFeatures(writer, cluster, ref isFirst);
        WriteAttributeIds(writer, cluster, ref isFirst);
        WriteCommandIds(writer, cluster, ref isFirst);
        WriteEventIds(writer, cluster, ref isFirst);
        foreach (var dataType in cluster.DataTypes)
        {
            Separate(writer, ref isFirst);
            switch (dataType)
            {
                case EnumDefinition enumType:
                    WriteEnum(writer, enumType);
                    break;

                case BitmapDefinition bitmap:
                    WriteBitmap(writer, bitmap);
                    break;

                case StructDefinition structType:
                    WriteStruct(writer, cluster.Name, structType);
                    break;
            }
        }

        writer.Close();
        return writer.ToString();
    }

    private static string WriteDeviceTypes(DataModelDefinition model)
    {
        var writer = StartFile(model.Version, usesValues: false);
        writer.Summary("The device type IDs.");
        writer.Line("public static class DeviceTypes");
        writer.Open();
        var isFirst = true;
        foreach (var deviceType in model.DeviceTypes)
        {
            Separate(writer, ref isFirst);
            writer.Summary($"{deviceType.SpecificationName}, revision {deviceType.Revision.ToString(CultureInfo.InvariantCulture)}.");
            writer.Line($"public const uint {deviceType.Name} = {CodeWriter.Hex(deviceType.Id)};");
        }

        writer.Close();
        return writer.ToString();
    }

    private static CodeWriter StartFile(string version, bool usesValues)
    {
        var writer = new CodeWriter();
        writer.Header("Namotion.Matter.Generator", version);
        if (usesValues)
        {
            writer.Line("using Namotion.Matter.Values;");
            writer.Line();
        }

        writer.Line($"namespace {Namespace};");
        writer.Line();
        return writer;
    }

    private static string GetClassSummary(ClusterDefinition cluster)
    {
        if (cluster.Name == "Globals")
        {
            return "The global attributes of every cluster and the global types that clusters use.";
        }

        if (cluster.Id is not { } id)
        {
            return $"The types of the {cluster.SpecificationName} that several clusters share.";
        }

        return $"The {cluster.SpecificationName} cluster ({CodeWriter.Hex(id)}).";
    }

    private static void WriteFeatures(CodeWriter writer, ClusterDefinition cluster, ref bool isFirst)
    {
        if (cluster.Features.Count == 0)
        {
            return;
        }

        Separate(writer, ref isFirst);
        writer.Summary("The features, as bits of the FeatureMap attribute.");
        writer.Line("[Flags]");
        writer.Line("public enum Feature : uint");
        writer.Open();
        foreach (var feature in cluster.Features)
        {
            writer.Summary($"{feature.Code}: {feature.SpecificationName}{GetConformanceSuffix(feature.Conformance)}.");
            writer.Line($"{feature.Name} = 1u << {feature.Bit.ToString(CultureInfo.InvariantCulture)},");
        }

        writer.Close();
    }

    private static void WriteAttributeIds(CodeWriter writer, ClusterDefinition cluster, ref bool isFirst)
    {
        if (cluster.Attributes.Count == 0)
        {
            return;
        }

        Separate(writer, ref isFirst);
        writer.Summary("The attribute IDs.");
        writer.Line("public static class Attributes");
        writer.Open();
        foreach (var attribute in cluster.Attributes)
        {
            var details = Describe(attribute.Type, cluster.Name) + (attribute.IsNullable ? ", nullable" : "") + (attribute.IsWritable ? ", writable" : "");
            writer.Summary(SummaryText(attribute.SpecificationName, attribute.Name, details + GetConformanceSuffix(attribute.Conformance), keepCase: attribute.Type.Kind == TypeKind.Primitive));
            writer.Line($"public const uint {attribute.Name} = {CodeWriter.Hex(attribute.Id)};");
        }

        writer.Close();
    }

    private static void WriteCommandIds(CodeWriter writer, ClusterDefinition cluster, ref bool isFirst)
    {
        if (cluster.Commands.Count == 0)
        {
            return;
        }

        Separate(writer, ref isFirst);
        writer.Summary("The command IDs.");
        writer.Line("public static class Commands");
        writer.Open();
        foreach (var command in cluster.Commands)
        {
            var details = command.Payload is null ? "no fields" : $"payload {MatterTypes.GetTypeName(command.Payload, cluster.Name)}";
            if (command.IsRequest)
            {
                details += command.ResponseName is null ? ", status response" : $", response {command.ResponseName}";
            }

            details += command.IsTimed ? ", requires a timed invoke" : "";
            writer.Summary(SummaryText(command.SpecificationName, command.Name, details + GetConformanceSuffix(command.Conformance)));
            writer.Line($"public const uint {command.Name} = {CodeWriter.Hex(command.Id)};");
        }

        writer.Close();
        writer.Line();
        writer.Summary("The wire names of the commands: the requests matterjs-server takes and the responses nodes send.");
        writer.Line("public static class CommandNames");
        writer.Open();
        foreach (var command in cluster.Commands)
        {
            writer.Line($"public const string {command.Name} = {CodeWriter.Literal(command.WireName)};");
        }

        writer.Close();
    }

    private static void WriteEventIds(CodeWriter writer, ClusterDefinition cluster, ref bool isFirst)
    {
        if (cluster.Events.Count == 0)
        {
            return;
        }

        Separate(writer, ref isFirst);
        writer.Summary("The event IDs.");
        writer.Line("public static class Events");
        writer.Open();
        foreach (var @event in cluster.Events)
        {
            var details = @event.Payload is null ? "no fields" : $"payload {MatterTypes.GetTypeName(@event.Payload, cluster.Name)}";
            writer.Summary(SummaryText(@event.SpecificationName, @event.Name, $"{@event.Priority} priority, {details}{GetConformanceSuffix(@event.Conformance)}"));
            writer.Line($"public const uint {@event.Name} = {CodeWriter.Hex(@event.Id)};");
        }

        writer.Close();
    }

    private static void WriteEnum(CodeWriter writer, EnumDefinition enumType)
    {
        writer.Line($"public enum {enumType.Name}");
        writer.Open();
        foreach (var item in enumType.Items)
        {
            writer.Line($"{item.Name} = {item.Value.ToString(CultureInfo.InvariantCulture)},");
        }

        writer.Close();
    }

    private static void WriteBitmap(CodeWriter writer, BitmapDefinition bitmap)
    {
        var (typeName, suffix) = bitmap.Underlying == PrimitiveType.UInt64 ? ("ulong", "ul") : ("uint", "u");
        writer.Line("[Flags]");
        writer.Line($"public enum {bitmap.Name} : {typeName}");
        writer.Open();
        foreach (var bitfield in bitmap.Bitfields)
        {
            var from = bitfield.FromBit.ToString(CultureInfo.InvariantCulture);
            if (bitfield.FromBit == bitfield.ToBit)
            {
                writer.Line($"{bitfield.Name} = 1{suffix} << {from},");
            }
            else
            {
                var width = bitfield.ToBit - bitfield.FromBit + 1;
                var mask = width == 64 ? ulong.MaxValue : (1ul << width) - 1;
                writer.Summary($"Bits {from} to {bitfield.ToBit.ToString(CultureInfo.InvariantCulture)}, a value rather than a flag: {bitfield.SpecificationName}");
                writer.Line($"{bitfield.Name} = 0x{mask.ToString("X", CultureInfo.InvariantCulture)}{suffix} << {from},");
            }
        }

        writer.Close();
    }

    private static void WriteStruct(CodeWriter writer, string currentClass, StructDefinition structType)
    {
        var isRead = structType.Kind != StructKind.Request;
        var isWritten = structType.Kind is StructKind.Struct or StructKind.Request;
        if (structType.Kind != StructKind.Struct)
        {
            writer.Summary($"The payload of the {structType.SpecificationName} {(structType.Kind == StructKind.Event ? "event" : "command")}.");
        }

        writer.Line(isWritten ? $"public sealed class {structType.Name} : IMatterPayload" : $"public sealed class {structType.Name}");
        writer.Open();
        WriteProperties(writer, currentClass, structType);
        if (isRead)
        {
            WriteRead(writer, currentClass, structType);
        }

        if (isWritten)
        {
            if (isRead)
            {
                writer.Line();
            }

            WriteWrite(writer, currentClass, structType);
        }

        // A request payload gets no text: the caller built it, and some carry secrets, such as a PIN.
        if (isRead)
        {
            writer.Line();
            WriteToString(writer, structType);
        }

        writer.Close();
    }

    // A mandatory field is required, also when its value can be null; an optional field can be left unset.
    private static void WriteProperties(CodeWriter writer, string currentClass, StructDefinition structType)
    {
        var remarks = structType.Kind switch
        {
            StructKind.Struct => "/// <remarks><see cref=\"Optional{T}.Absent\"/>, the default, when the field is left out, on read and write; a present null is null on the wire.</remarks>",
            StructKind.Request => "/// <remarks><see cref=\"Optional{T}.Absent\"/>, the default, leaves the field out; a present null writes null.</remarks>",
            _ => "/// <remarks><see cref=\"Optional{T}.Absent\"/> when the node leaves the field out; a present null when it sends null.</remarks>"
        };
        foreach (var field in structType.Fields)
        {
            if (field is { IsOptional: true, IsNullable: true })
            {
                writer.Line(remarks);
            }

            writer.Line($"public {(field.IsOptional ? "" : "required ")}{MatterTypes.GetFieldTypeName(field, currentClass)} {field.Name} {{ get; init; }}");
            writer.Line();
        }
    }

    private static void WriteRead(CodeWriter writer, string currentClass, StructDefinition structType)
    {
        writer.Summary("Reads the value; a mandatory field that cannot be null throws FormatException when it is missing or null.");
        writer.Line($"public static {structType.Name} Read(MatterValue value) => new()");
        writer.Open();
        foreach (var field in structType.Fields)
        {
            var tag = field.Id.ToString(CultureInfo.InvariantCulture);
            var name = CodeWriter.Literal(field.WireName);
            if (field is { IsOptional: true, IsNullable: true })
            {
                var local = $"field{tag}";
                writer.Line($"{field.Name} = value.TryGetField({tag}, {name}, out var {local}) ? new {MatterTypes.GetFieldTypeName(field, currentClass)}({local}.IsNull ? null : {MatterTypes.GetReadExpression(field.Type, local, currentClass)}) : default,");
            }
            else if (field.IsNullable || field.IsOptional)
            {
                var local = $"field{tag}";
                writer.Line($"{field.Name} = MatterFields.Optional(value, {tag}, {name}) is {{ IsNull: false }} {local} ? {MatterTypes.GetReadExpression(field.Type, local, currentClass)} : null,");
            }
            else
            {
                writer.Line($"{field.Name} = {MatterTypes.GetReadExpression(field.Type, $"MatterFields.Required(value, {tag}, {name})", currentClass)},");
            }
        }

        writer.Close(";");
    }

    private static void WriteWrite(CodeWriter writer, string currentClass, StructDefinition structType)
    {
        writer.Line("public void Write(IMatterValueWriter writer)");
        writer.Open();
        writer.Line("writer.WriteStartStruct();");
        foreach (var field in structType.Fields)
        {
            WriteField(writer, currentClass, field);
        }

        writer.Line("writer.WriteEndStruct();");
        writer.Close();
    }

    // An absent optional field is left out, as on the wire; a null mandatory field, or a present null optional one, shows as null.
    private static void WriteToString(CodeWriter writer, StructDefinition structType)
    {
        writer.Line("public override string ToString()");
        writer.Open();
        writer.Line("var text = new System.Text.StringBuilder(\"{\");");
        foreach (var field in structType.Fields)
        {
            var append = $"MatterText.AppendField(text, {CodeWriter.Literal(field.Name)}, {field.Name}";
            writer.Line(field switch
            {
                { IsOptional: true, IsNullable: true } => $"if ({field.Name}.IsPresent) {append}.Value);",
                { IsOptional: true } => $"if ({field.Name} is not null) {append});",
                _ => $"{append});"
            });
        }

        writer.Line("return text.Append('}').ToString();");
        writer.Close();
    }

    // An absent optional field is left out; a null mandatory field, or a present null optional one, is written as null.
    private static void WriteField(CodeWriter writer, string currentClass, FieldDefinition field)
    {
        var tag = field.Id.ToString(CultureInfo.InvariantCulture);
        var fieldName = $"writer.WriteFieldName({tag}, {CodeWriter.Literal(field.WireName)});";
        var local = $"field{tag}";
        if (field is { IsOptional: true, IsNullable: true })
        {
            writer.Line($"if ({field.Name}.IsPresent)");
            writer.Open();
            writer.Line(fieldName);
            WriteNullable(writer, currentClass, field, $"{field.Name}.Value", local);
            writer.Close();
            return;
        }

        if (!field.IsOptional)
        {
            writer.Line(fieldName);
        }

        if (!field.IsOptional && !field.IsNullable)
        {
            WriteStatements(writer, field.Type, field.Name, currentClass);
        }
        else if (field.IsNullable)
        {
            WriteNullable(writer, currentClass, field, field.Name, local);
        }
        else
        {
            writer.Line($"if ({field.Name} is {{ }} {local})");
            writer.Open();
            writer.Line(fieldName);
            WriteStatements(writer, field.Type, local, currentClass);
            writer.Close();
        }
    }

    private static void WriteNullable(CodeWriter writer, string currentClass, FieldDefinition field, string value, string local)
    {
        writer.Line($"if ({value} is {{ }} {local})");
        writer.Open();
        WriteStatements(writer, field.Type, local, currentClass);
        writer.Close();
        writer.Line("else");
        writer.Open();
        writer.Line("writer.WriteNull();");
        writer.Close();
    }

    private static void WriteStatements(CodeWriter writer, TypeReference type, string value, string currentClass)
    {
        foreach (var statement in MatterTypes.GetWriteStatements(type, value, currentClass))
        {
            writer.Line(statement);
        }
    }

    // The specification name leads the summary only when it differs from the C# name. Details that start with a
    // primitive type name such as uint8 keep its spelling.
    private static string SummaryText(string specificationName, string name, string details, bool keepCase = false)
    {
        if (specificationName != name)
        {
            return $"{specificationName}: {details}.";
        }

        return keepCase ? $"{details}." : $"{char.ToUpperInvariant(details[0])}{details[1..]}.";
    }

    private static string Describe(TypeReference type, string currentClass) => type.Kind switch
    {
        TypeKind.Primitive => DescribePrimitive(type),
        TypeKind.List => $"list of {Describe(type.EntryType!, currentClass)}",
        _ => MatterTypes.GetTypeName(type, currentClass)
    };

    // An overridden count of seconds names its Matter integer type, since the replacement type names are not Matter types.
    private static string DescribePrimitive(TypeReference type) => type.Primitive switch
    {
        PrimitiveType.LocalEpochSeconds or PrimitiveType.LocalEpochMicroseconds => $"{type.Name} local time",
        PrimitiveType.ElapsedSeconds => "uint32 seconds",
        PrimitiveType.ElapsedSeconds16 => "uint16 seconds",
        PrimitiveType.ElapsedSeconds8 => "uint8 seconds",
        PrimitiveType.OffsetSeconds16 => "int16 seconds",
        PrimitiveType.OffsetSeconds32 => "int32 seconds",
        _ => type.Name
    };

    private static string GetConformanceSuffix(Conformance conformance) => conformance.Kind switch
    {
        ConformanceKind.Provisional => ", provisional",
        ConformanceKind.Deprecated => ", deprecated",
        _ => ""
    };

    private static void Separate(CodeWriter writer, ref bool isFirst)
    {
        if (!isFirst)
        {
            writer.Line();
        }

        isFirst = false;
    }
}
