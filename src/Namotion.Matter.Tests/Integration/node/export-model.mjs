// Exports the standard Matter model of the pinned matter.js to the JSON Namotion.Matter.Generator reads.
// Usage: node export-model.mjs <output.json>
import { readFileSync, writeFileSync } from "node:fs";
import { Conformance, Matter, Specification } from "@matter/main/model";

const FABRIC_INDEX_TAG = 0xfe;
const GLOBAL_ATTRIBUTE_IDS = 0xfff0;
const FEATURE_MAP_ID = 0xfffc;
const byId = (a, b) => a.id - b.id;
const byName = (a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0);

// A derived cluster restates an element without a type; matter.js then names the element itself as its type, so the
// type is that of the element it shadows.
function definitionOf(model) {
    let definition = model;
    while (definition.type === undefined && definition.shadow) {
        definition = definition.shadow;
    }
    return definition;
}

// The kind of the first term of the conformance and whether it depends on features, attributes or other conditions.
function conformanceOf(model) {
    const kind = ast => {
        switch (ast.type) {
            case Conformance.Special.Empty: return ["none", false];
            case Conformance.Special.Desc: return ["described", false];
            case Conformance.Flag.Mandatory: return ["mandatory", false];
            case Conformance.Flag.Optional: return ["optional", false];
            case Conformance.Flag.Provisional: return ["provisional", false];
            case Conformance.Flag.Deprecated: return ["deprecated", false];
            case Conformance.Flag.Disallowed:
            case Conformance.Flag.Obsolete: return ["disallowed", false];
            case Conformance.Special.OptionalIf: return ["optional", true];
            case Conformance.Special.Choice: return kind(ast.param.expr);
            case Conformance.Special.Otherwise: return [kind(ast.param[0])[0], true];
            default: return ["mandatory", true];
        }
    };
    const [conformance, conditional] = kind(model.effectiveConformance.ast);
    return conditional ? { conformance, conditional } : { conformance };
}

// The property name is matter.js's wire name; it is left out when it is the name with a lower case first letter.
function named(model) {
    const { name, propertyName } = model;
    return propertyName === name[0].toLowerCase() + name.slice(1) ? { name } : { name, propertyName };
}

// An inline enum or struct (Thermostat's atomic commands, Color Control's ColorLoopActive) becomes a datatype of the
// cluster, named after the field.
function typeOf(model, inline) {
    const definition = definitionOf(model);
    if (definition.type === "list") {
        return { type: "list", entry: typeOf(definition.listEntry, inline).type };
    }
    if (definition.type === "FabricIndex") {
        return { type: "fabric-idx" };
    }
    const isInline = definition.tag !== "datatype" && ["enum8", "enum16", "struct"].includes(definition.type) &&
        definition.children.some(child => child.tag === "field");
    if (!isInline) {
        return { type: definition.type };
    }
    const name = (definition.name === "entry" ? definition.parent.name : definition.name) + (definition.type === "struct" ? "Struct" : "Enum");
    inline.push(datatypeOf(definition, inline, name));
    return { type: name };
}

function fieldsOf(model, inline) {
    return [...model.members]
        .filter(member => member.tag === "field" && member.id !== undefined)
        .sort(byId)
        .map(field => ({ id: field.id, ...named(field), ...typeOf(field, inline), ...(field.nullable ? { nullable: true } : {}), ...conformanceOf(field) }));
}

function datatypeOf(datatype, inline, name) {
    const head = name === undefined ? named(datatype) : { name };
    const base = definitionOf(datatype).type;
    switch (datatype.effectiveMetatype) {
        case "enum":
            // A range of values (manufacturer codes) has no ID and is no item.
            return {
                ...head, kind: "enum", base,
                items: [...datatype.members].filter(item => item.id !== undefined).sort(byId)
                    .map(item => ({ value: item.id, ...named(item), ...conformanceOf(item) })),
            };
        case "bitmap":
            return {
                ...head, kind: "bitmap", base,
                bits: [...datatype.members]
                    .map(bit => ({ from: bit.constraint.value ?? bit.constraint.min, to: bit.constraint.value ?? bit.constraint.max, ...named(bit), ...conformanceOf(bit) }))
                    .sort((a, b) => a.from - b.from),
            };
        case "object": {
            // matter.js states the FabricIndex field of a fabric-scoped struct but does not mark the struct.
            const fields = fieldsOf(datatype, inline);
            return { ...head, kind: "struct", ...(fields.some(field => field.id === FABRIC_INDEX_TAG) ? { fabricScoped: true } : {}), fields };
        }
        default:
            return { ...head, kind: "alias", base };
    }
}

function clusterOf(cluster) {
    const inline = [];
    const own = tag => cluster.children.filter(child => child.tag === tag);
    const featureMap = own("attribute").find(attribute => attribute.id === FEATURE_MAP_ID);
    const result = {
        ...(cluster.id === undefined ? {} : { id: cluster.id }),
        ...named(cluster),
        revision: cluster.revision,
        ...(cluster.type ? { base: cluster.type } : {}),
        features: (featureMap?.children ?? [])
            .map(feature => ({ bit: feature.constraint.value, code: feature.name, name: feature.title ?? feature.name, ...conformanceOf(feature) }))
            .sort((a, b) => a.bit - b.bit),
        attributes: own("attribute").filter(attribute => attribute.id < GLOBAL_ATTRIBUTE_IDS).sort(byId).map(attribute => ({
            id: attribute.id,
            ...named(attribute),
            ...(attribute.effectiveType ? typeOf(attribute, inline) : {}),
            ...(attribute.nullable ? { nullable: true } : {}),
            ...(attribute.writable ? { writable: true } : {}),
            ...conformanceOf(attribute),
        })),
        // A request and its response can share an ID, so commands sort by ID and then requests first.
        commands: own("command").sort((a, b) => a.id - b.id || (a.effectiveDirection === "request" ? -1 : 1)).map(command => ({
            id: command.id,
            ...named(command),
            direction: command.effectiveDirection,
            ...(command.effectiveResponse && command.effectiveResponse !== "status" ? { response: command.effectiveResponse } : {}),
            ...(command.effectiveAccess.timed ? { timed: true } : {}),
            ...(command.fabricScoped ? { fabricScoped: true } : {}),
            ...conformanceOf(command),
            // Level Control's *WithOnOff commands take the fields of the command they name as their type.
            ...(command.type ? { payloadOf: command.type } : { fields: fieldsOf(command, inline) }),
        })),
        events: own("event").sort(byId).map(event => ({
            id: event.id, ...named(event), priority: event.priority, ...conformanceOf(event), fields: fieldsOf(event, inline),
        })),
    };
    result.datatypes = [...own("datatype").map(datatype => datatypeOf(datatype, inline)), ...inline].sort(byName);
    return result;
}

// Objects that fit on a line stay on one line, so the file is small and still diffable.
function format(value, indent = "") {
    const compact = JSON.stringify(value);
    if (value === null || typeof value !== "object" || compact.length + indent.length <= 160) {
        return compact;
    }
    const inner = indent + "  ";
    if (Array.isArray(value)) {
        return `[\n${value.map(item => inner + format(item, inner)).join(",\n")}\n${indent}]`;
    }
    return `{\n${Object.entries(value).map(([key, item]) => `${inner}${JSON.stringify(key)}: ${format(item, inner)}`).join(",\n")}\n${indent}}`;
}

const modelPackage = JSON.parse(readFileSync(new URL("node_modules/@matter/model/package.json", import.meta.url), "utf8"));
const model = {
    modelPackage: modelPackage.name,
    modelVersion: modelPackage.version,
    specification: Specification.REVISION,
    globalAttributes: Matter.children
        .filter(child => child.tag === "attribute" && child.type !== undefined)
        .sort(byId)
        .map(attribute => ({ id: attribute.id, ...named(attribute), ...typeOf(attribute, []), ...conformanceOf(attribute) })),
    globalTypes: Matter.children
        .filter(child => child.tag === "datatype" && ["enum", "bitmap", "object"].includes(child.effectiveMetatype) && child.children.length > 0)
        .sort(byName)
        .map(datatype => datatypeOf(datatype, [])),
    clusters: Matter.clusters.map(clusterOf).sort(byName),
    deviceTypes: Matter.children
        .filter(child => child.tag === "deviceType" && child.id !== undefined)
        .sort(byId)
        .map(deviceType => ({ id: deviceType.id, ...named(deviceType), revision: deviceType.revision, class: deviceType.classification })),
};

writeFileSync(process.argv[2], format(model) + "\n");
