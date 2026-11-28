// Prints the wire names matter.js uses for commands, events and struct fields, by ID, as JSON. Struct fields are nested
// where an attribute, command field or event field refers to the struct, also through a list.
// Usage: node dump-names.mjs
import { Matter } from "@matter/main/model";

function fieldsOf(model, depth) {
    // The data model has no recursive structs; the depth only guards against a model error.
    if (depth > 8) {
        return [];
    }

    return model.members
        .filter(member => member.id !== undefined)
        .map(member => ({ id: member.id, name: member.propertyName, fields: nestedFieldsOf(member, depth + 1) }));
}

function nestedFieldsOf(model, depth) {
    switch (model?.effectiveMetatype) {
        case "object":
            return fieldsOf(model, depth);
        case "array":
            return nestedFieldsOf(model.members.at(0), depth);
        default:
            return [];
    }
}

const clusters = Matter.clusters
    .filter(cluster => cluster.id !== undefined)
    .map(cluster => ({
        id: cluster.id,
        attributes: cluster.attributes.map(attribute => ({ id: attribute.id, fields: nestedFieldsOf(attribute, 0) })),
        commands: cluster.commands.map(command => ({ id: command.id, name: command.propertyName, isRequest: command.isRequest, fields: fieldsOf(command, 0) })),
        events: cluster.events.map(event => ({ id: event.id, name: event.propertyName, fields: fieldsOf(event, 0) })),
    }));

process.stdout.write(JSON.stringify({ clusters }));
