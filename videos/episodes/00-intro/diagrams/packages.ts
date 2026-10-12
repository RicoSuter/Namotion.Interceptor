import type {FlowDefinition, FlowNodeDefinition} from '../../../theme/flowLayout';

/** Reveal steps of the package diagram, in the order the packages chapter names them. */
export const packageSteps = {
  core: 0,
  generator: 1,
  tracking: 2,
  validation: 3,
  registry: 4,
  hosting: 5,
  connectors: 6,
  mqtt: 7,
  opcua: 8,
  dynamic: 8,
  websocket: 9,
  modbus: 10,
  aspnetcore: 11,
  blazor: 12,
  graphql: 13,
  mcp: 14,
} as const;

const width = 236;
const height = 80;
/** Vertical centers of the layers, from the core at the bottom to the top layer. */
const layer = [330, 180, 30, -120, -270] as const;

function node(id: keyof typeof packageSteps, label: string, color: FlowNodeDefinition['color'], x: number, y: number, nodeWidth = width): FlowNodeDefinition {
  return {id, label, color, step: packageSteps[id], width: nodeWidth, height, position: {x, y}};
}

/**
 * The packages and their project dependencies, every node placed by hand so no edge crosses another or passes
 * through a node: the core at the bottom, dependents above their dependencies, and edges from a package down to the
 * package it depends on. OPC UA and Dynamic share the left edge, so their edge runs where no other edge does. The
 * generator has no project dependency; scenes draw its dashed arrow to the core themselves.
 */
export const packageFlow: FlowDefinition = {
  direction: 'down',
  nodes: [
    node('core', 'Core', 'neutral', 0, layer[0], 300),
    node('generator', 'Generator', 'neutral', 560, layer[0]),
    node('dynamic', 'Dynamic', 'neutral', -760, layer[0]),
    node('tracking', 'Tracking', 'green', 0, layer[1], 460),
    node('blazor', 'Blazor', 'blue', -560, layer[2]),
    node('validation', 'Validation', 'cyan', -280, layer[2]),
    node('registry', 'Registry', 'purple', 0, layer[2]),
    node('hosting', 'Hosting', 'orange', 280, layer[2]),
    node('graphql', 'GraphQL', 'blue', 560, layer[2]),
    node('aspnetcore', 'ASP.NET Core', 'blue', -300, layer[3]),
    node('connectors', 'Connectors', 'pink', 0, layer[3]),
    node('mcp', 'MCP', 'blue', 300, layer[3]),
    node('opcua', 'OPC UA', 'pink', -760, layer[4]),
    node('mqtt', 'MQTT', 'pink', -380, layer[4]),
    node('websocket', 'WebSocket', 'pink', 0, layer[4]),
    node('modbus', 'Modbus', 'pink', 380, layer[4]),
  ],
  edges: [
    {from: 'tracking', to: 'core'},
    {from: 'validation', to: 'tracking'},
    {from: 'registry', to: 'tracking'},
    {from: 'hosting', to: 'tracking'},
    {from: 'connectors', to: 'registry'},
    {from: 'mqtt', to: 'connectors'},
    {from: 'opcua', to: 'connectors'},
    {from: 'opcua', to: 'dynamic'},
    {from: 'dynamic', to: 'core'},
    {from: 'websocket', to: 'connectors'},
    {from: 'modbus', to: 'connectors'},
    {from: 'aspnetcore', to: 'registry'},
    {from: 'aspnetcore', to: 'connectors'},
    {from: 'aspnetcore', to: 'validation'},
    {from: 'blazor', to: 'tracking'},
    {from: 'graphql', to: 'tracking'},
    {from: 'mcp', to: 'registry'},
  ],
};

/** The packages this video uses, highlighted as its roadmap. */
export const roadmapPackages = ['core', 'generator', 'tracking', 'registry', 'validation', 'mqtt', 'aspnetcore', 'graphql'] as const;

export const connectorPackages = ['mqtt', 'opcua', 'websocket', 'modbus'] as const;
