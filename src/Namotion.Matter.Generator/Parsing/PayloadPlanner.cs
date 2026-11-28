using Namotion.Matter.Generator.Model;

namespace Namotion.Matter.Generator.Parsing;

/// <summary>
/// Decides which class declares the payload record of a command or event and what the record is called. A derived
/// cluster reuses its base's record while the fields and their resolved types are the same there.
/// </summary>
internal sealed class PayloadPlanner(TypeResolver types, NameResolver names, IReadOnlyDictionary<(string Cluster, string Command), string> sharedPayloads)
{
    public IReadOnlyList<RawField> GetFields(ClassPlan plan, RawCommand command)
        => IsShared(plan, command) ? GetSharedSource(plan, command).Fields : command.Fields;

    /// <summary>Gets whether the command's fields are those of another command, whose record it reuses.</summary>
    public bool IsShared(ClassPlan plan, RawCommand command) => sharedPayloads.ContainsKey((plan.SpecificationName, command.Name));

    /// <summary>Gets the command whose record is the payload: the command itself, or the source of a shared payload.</summary>
    public RawCommand GetPayloadCommand(ClassPlan plan, RawCommand command) => IsShared(plan, command) ? GetSharedSource(plan, command) : command;

    public ClassPlan GetOwner(ClassPlan plan, RawCommand command)
    {
        var inherited = plan.Base?.GetCommands().FirstOrDefault(candidate => candidate.Id == command.Id && candidate.IsRequest == command.IsRequest);
        return inherited is not null && HaveSameResolution(plan, GetFields(plan, command), GetFields(plan.Base!, inherited))
            ? GetOwner(plan.Base!, inherited)
            : plan;
    }

    public ClassPlan GetOwner(ClassPlan plan, RawEvent @event)
    {
        var inherited = plan.Base?.GetEvents().FirstOrDefault(candidate => candidate.Id == @event.Id);
        return inherited is not null && HaveSameResolution(plan, @event.Fields, inherited.Fields)
            ? GetOwner(plan.Base!, inherited)
            : plan;
    }

    public string GetRecordName(ClassPlan owner, RawCommand command)
    {
        var name = names.GetIdentifier($"{owner.Name}.{command.Name}", command.Name);
        var suffix = IsRequest(command) ? "Request" : "Response";
        return name.EndsWith(suffix, StringComparison.Ordinal) ? name : name + suffix;
    }

    public string GetRecordName(ClassPlan owner, RawEvent @event) => names.GetIdentifier($"{owner.Name}.{@event.Name}", @event.Name) + "Event";

    public static bool IsRequest(RawCommand command) => command.IsRequest;

    private RawCommand GetSharedSource(ClassPlan plan, RawCommand command)
    {
        var sourceName = sharedPayloads[(plan.SpecificationName, command.Name)];
        return plan.GetCommands().FirstOrDefault(candidate => candidate.Name == sourceName)
            ?? throw new InvalidDataException($"{plan.Name}.{command.Name}: the shared payload command '{sourceName}' does not exist.");
    }

    private bool HaveSameResolution(ClassPlan plan, IReadOnlyList<RawField> fields, IReadOnlyList<RawField> inheritedFields)
        => RawShapes.HaveSameShape(fields, inheritedFields) && fields.All(field => field.Type is null ||
            types.Resolve(plan, field.Type, field.EntryType, field.Name) == types.Resolve(plan.Base!, field.Type, field.EntryType, field.Name));
}
