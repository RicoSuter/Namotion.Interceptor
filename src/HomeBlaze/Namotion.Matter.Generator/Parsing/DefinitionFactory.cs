using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Model.Types;
using Namotion.Matter.Generator.Parsing.Raw;
using Namotion.Matter.Generator.Parsing.Resolution;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>Creates the resolved definitions of a class plan.</summary>
internal sealed class DefinitionFactory(TypeResolver types, NameResolver names, PayloadPlanner payloads, LocalTimeResolver localTimes)
{
    public ClusterDefinition CreateClass(ClassPlan plan)
    {
        var isConcrete = plan.Id is not null;
        var commands = plan.GetCommands().Where(command => IsPresent(command.Conformance)).OrderBy(command => command.Id).ThenBy(command => command.IsRequest ? 0 : 1).ToArray();
        var events = plan.GetEvents().Where(@event => IsPresent(@event.Conformance)).OrderBy(@event => @event.Id).ToArray();
        var dataTypeFactory = new DataTypeFactory(this, names);
        var dataTypes = plan.Declared.Values.Select(dataType => dataTypeFactory.Create(plan, dataType)).Concat(CreateRecords(plan, commands, events)).ToArray();
        return new ClusterDefinition(
            plan.Name,
            plan.SpecificationName,
            plan.Id,
            plan.Revision,
            plan.Base?.Name,
            isConcrete ? plan.GetFeatures().Where(feature => IsPresent(feature.Conformance)).OrderBy(feature => feature.Bit).Select(feature => CreateFeature(plan, feature)).ToArray() : [],
            isConcrete ? plan.GetAttributes().Where(attribute => IsGenerated(attribute.Conformance, attribute.Type)).OrderBy(attribute => attribute.Id).Select(attribute => CreateAttribute(plan, attribute)).ToArray() : [],
            isConcrete ? commands.Select(command => CreateCommand(plan, command)).ToArray() : [],
            isConcrete ? events.Select(@event => CreateEvent(plan, @event)).ToArray() : [],
            dataTypes);
    }

    public AttributeDefinition CreateAttribute(ClassPlan plan, RawAttribute attribute)
    {
        var path = $"{plan.Name}.{attribute.Name}";
        return new AttributeDefinition(attribute.Id, names.GetIdentifier(path, attribute.Name), attribute.Name,
            localTimes.Apply(plan, path, types.Resolve(plan, attribute.Type, attribute.EntryType, path)), attribute.IsNullable, attribute.IsWritable, attribute.Conformance);
    }

    // The records of the commands and events whose payload this class declares; derived clusters reuse them.
    private IEnumerable<StructDefinition> CreateRecords(ClassPlan plan, IReadOnlyList<RawCommand> commands, IReadOnlyList<RawEvent> events)
    {
        foreach (var command in commands.Where(command => !payloads.IsShared(plan, command) && HasPayload(command.Fields) && payloads.GetOwner(plan, command) == plan))
        {
            var kind = command.IsRequest ? StructKind.Request : StructKind.Response;
            yield return new StructDefinition(payloads.GetRecordName(plan, command), command.Name, kind, CreateFields(plan, plan, command.Fields, $"{plan.Name}.{command.Name}"));
        }

        foreach (var @event in events.Where(@event => HasPayload(@event.Fields) && payloads.GetOwner(plan, @event) == plan))
        {
            yield return new StructDefinition(payloads.GetRecordName(plan, @event), @event.Name, StructKind.Event, CreateFields(plan, plan, @event.Fields, $"{plan.Name}.{@event.Name}"));
        }
    }

    private FeatureDefinition CreateFeature(ClassPlan plan, RawFeature feature)
        => new(feature.Bit, feature.Code, names.GetIdentifier($"{plan.Name}.{feature.Name}", feature.Name), feature.Name, feature.Conformance);

    private CommandDefinition CreateCommand(ClassPlan plan, RawCommand command)
    {
        var path = $"{plan.Name}.{command.Name}";
        var payloadCommand = payloads.GetPayloadCommand(plan, command);
        var payloadOwner = payloads.GetOwner(plan, payloadCommand);
        return new CommandDefinition(
            command.Id,
            names.GetIdentifier(path, command.Name),
            command.Name,
            names.GetWireName(command.Name),
            command.IsRequest,
            command.Response is null or "Y" or "N" ? null : names.GetIdentifier($"{plan.Name}.{command.Response}", command.Response),
            command.IsTimed,
            CreateFields(plan, payloadOwner, payloadCommand.Fields, $"{payloadOwner.Name}.{payloadCommand.Name}"),
            !HasPayload(payloadCommand.Fields) ? null : CreateRecordReference(payloads.GetRecordName(payloadOwner, payloadCommand), payloadOwner),
            command.Conformance);
    }

    private EventDefinition CreateEvent(ClassPlan plan, RawEvent @event)
    {
        var path = $"{plan.Name}.{@event.Name}";
        var owner = payloads.GetOwner(plan, @event);
        return new EventDefinition(
            @event.Id,
            names.GetIdentifier(path, @event.Name),
            @event.Name,
            names.GetWireName(@event.Name),
            @event.Priority ?? "info",
            CreateFields(plan, owner, @event.Fields, $"{owner.Name}.{@event.Name}"),
            !HasPayload(@event.Fields) ? null : CreateRecordReference(payloads.GetRecordName(owner, @event), owner),
            @event.Conformance);
    }

    private static TypeReference CreateRecordReference(string name, ClassPlan owner) => TypeReference.ForDeclared(TypeKind.Struct, name, owner.Name);

    // The scope resolves the field types; the owner is the class whose name starts the path.
    public FieldDefinition[] CreateFields(ClassPlan scope, ClassPlan owner, IReadOnlyList<RawField> fields, string path)
        => fields.Where(field => IsGenerated(field.Conformance, field.Type))
            .Select(field =>
            {
                var fieldPath = $"{path}.{field.Name}";
                return new FieldDefinition(field.Id, names.GetIdentifier(fieldPath, field.Name), field.Name, names.GetWireName(field.Name),
                    localTimes.Apply(owner, fieldPath, types.Resolve(scope, field.Type, field.EntryType, fieldPath)), field.IsNullable, !field.Conformance.IsAlwaysMandatory, field.Conformance);
            })
            .ToArray();

    // A command or event gets a payload record when it has a field that is generated.
    private static bool HasPayload(IReadOnlyList<RawField> fields) => fields.Any(field => IsGenerated(field.Conformance, field.Type));

    // A deprecated element without type only reserves its ID; any other element without type is generated and fails
    // in TypeResolver.Resolve.
    private static bool IsGenerated(Conformance conformance, string? type)
        => IsPresent(conformance) && (type is not null || conformance.Kind != ConformanceKind.Deprecated);

    public static bool IsPresent(Conformance conformance) => conformance.Kind != ConformanceKind.Disallowed;
}
