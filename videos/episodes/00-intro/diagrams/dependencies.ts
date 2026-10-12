import type {FlowDefinition} from '../../../theme/flowLayout';

/**
 * What the derived properties read: the boiler's hot flag reads its temperatures, and the machine's status and
 * ready flag read the boiler's temperatures and the machine's state.
 */
export const dependencyFlow: FlowDefinition = {
  direction: 'right',
  nodeSpacing: 40,
  // Wide enough that the edges between the outer rows still leave and enter the nodes from the side.
  layerSpacing: 250,
  nodes: [
    {id: 'temperature', label: 'Temperature', detail: 'Boiler', color: 'pink', width: 330},
    {id: 'target', label: 'TargetTemperature', detail: 'Boiler', color: 'pink', width: 330},
    {id: 'state', label: 'State', detail: 'Coffee machine', color: 'purple', width: 330},
    {id: 'isHot', label: 'IsHot', detail: 'Boiler', color: 'pink', width: 260},
    {id: 'status', label: 'Status', detail: 'Coffee machine', color: 'purple', width: 260},
    {id: 'isReady', label: 'IsReady', detail: 'Coffee machine', color: 'purple', width: 260},
  ],
  edges: [
    {from: 'temperature', to: 'isHot'},
    {from: 'target', to: 'isHot'},
    {from: 'temperature', to: 'status'},
    {from: 'target', to: 'status'},
    {from: 'state', to: 'status'},
    {from: 'temperature', to: 'isReady'},
    {from: 'target', to: 'isReady'},
    {from: 'state', to: 'isReady'},
  ],
};
