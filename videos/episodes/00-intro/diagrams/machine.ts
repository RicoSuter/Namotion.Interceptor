import type {FlowDefinition} from '../../../theme/flowLayout';

const children = [
  {id: 'boiler', label: 'Boiler', color: 'pink'},
  {id: 'pump', label: 'Pump', color: 'blue'},
  {id: 'tank', label: 'Water tank', color: 'cyan'},
  {id: 'hopper', label: 'Bean hopper', color: 'orange'},
  {id: 'recipes', label: 'Recipes', color: 'green'},
] as const;

/**
 * The coffee machine as an object graph, top down. The boiler comes first, the machine appears above it, then
 * the other children in the order the narration names them.
 */
export const machineFlow: FlowDefinition = {
  direction: 'down',
  nodeSpacing: 36,
  layerSpacing: 130,
  nodes: [
    {id: 'machine', label: 'Coffee machine', color: 'purple', width: 280, step: 1},
    ...children.map((child, index) => ({...child, width: 236, step: index === 0 ? 0 : index + 1})),
  ],
  edges: children.map(child => ({from: 'machine', to: child.id})),
};

export const machineChildren = children.map(child => child.id);

/** The same tree with every node gray and visible from the first step. */
export const plainMachineFlow: FlowDefinition = {
  ...machineFlow,
  nodes: machineFlow.nodes.map(node => ({...node, color: 'neutral', step: 0})),
  edges: machineFlow.edges.map(edge => ({...edge})),
};

/** The same tree with every node visible from the first step. */
export const fullMachineFlow: FlowDefinition = {
  ...machineFlow,
  nodes: machineFlow.nodes.map(node => ({...node, step: 0})),
  edges: machineFlow.edges.map(edge => ({...edge})),
};
