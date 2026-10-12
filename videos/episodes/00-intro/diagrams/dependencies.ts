import type {FlowDefinition} from '../../../theme/flowLayout';

/**
 * What the derived properties read: the boiler's hot flag reads its temperatures, and the machine's status and
 * ready flag read the boiler's temperatures and the machine's state. Colors name the owner, boiler pink and
 * machine purple.
 */
export const dependencyFlow: FlowDefinition = {
  direction: 'right',
  nodeSpacing: 70,
  // Wide enough that the edges between the outer rows still leave and enter the nodes from the side.
  layerSpacing: 250,
  nodes: [
    {id: 'temperature', label: 'Temperature', color: 'pink', width: 330},
    {id: 'target', label: 'TargetTemperature', color: 'pink', width: 330},
    {id: 'state', label: 'State', color: 'purple', width: 330},
    {id: 'isHot', label: 'IsHot', color: 'pink', width: 260},
    {id: 'status', label: 'Status', color: 'purple', width: 260},
    {id: 'isReady', label: 'IsReady', color: 'purple', width: 260},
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
