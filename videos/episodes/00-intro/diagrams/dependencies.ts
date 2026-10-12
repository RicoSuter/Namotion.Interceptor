import type {FlowDefinition} from '../../../theme/flowLayout';

/**
 * What the derived properties read: the boiler's hot flag reads its temperatures, and the machine's status and
 * ready flag read the boiler's temperatures and the machine's state. Colors name the owner, boiler pink and
 * machine purple. The two temperatures sit left and right of the derived properties and the state between the two
 * properties it feeds, so no edge crosses another. The side columns keep a horizontal gap at least as large as
 * the vertical one, so every edge from a temperature enters its target from the side.
 */
export const dependencyFlow: FlowDefinition = {
  direction: 'right',
  nodes: [
    {id: 'temperature', label: 'Temperature', color: 'pink', width: 260, position: {x: -380, y: 0}},
    {id: 'isHot', label: 'IsHot', color: 'pink', width: 220, position: {x: 0, y: -225}},
    {id: 'status', label: 'Status', color: 'purple', width: 220, position: {x: 0, y: -75}},
    {id: 'state', label: 'State', color: 'purple', width: 220, position: {x: 0, y: 75}},
    {id: 'isReady', label: 'IsReady', color: 'purple', width: 220, position: {x: 0, y: 225}},
    {id: 'target', label: 'TargetTemperature', color: 'pink', width: 310, position: {x: 405, y: 0}},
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
