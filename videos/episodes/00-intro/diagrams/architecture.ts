import type {FlowDefinition} from '../../../theme/flowLayout';

/** Reveal steps of the architecture, in the order the MQTT and web chapters build it. */
export const architectureSteps = {apps: 0, simulator: 1, broker: 2, sync: 3, swagger: 4, graphql: 5} as const;

/** The sample's two apps, the broker the machine app hosts, and the web pages of the dashboard app. */
export const architectureFlow: FlowDefinition = {
  direction: 'right',
  nodeSpacing: 64,
  layerSpacing: 110,
  nodes: [
    {id: 'simulator', label: 'Simulator', color: 'orange', width: 240, step: architectureSteps.simulator},
    {id: 'machine', label: 'Machine app', color: 'purple', width: 250, step: architectureSteps.apps},
    {id: 'broker', label: 'MQTT broker', color: 'pink', width: 250, step: architectureSteps.broker},
    {id: 'dashboard', label: 'Dashboard app', color: 'green', width: 260, step: architectureSteps.apps},
    {id: 'swagger', label: 'Swagger UI', color: 'blue', width: 240, step: architectureSteps.swagger},
    {id: 'graphql', label: 'GraphQL', color: 'blue', width: 240, step: architectureSteps.graphql},
  ],
  edges: [
    {from: 'simulator', to: 'machine'},
    {from: 'machine', to: 'broker'},
    {from: 'broker', to: 'dashboard', step: architectureSteps.sync},
    {from: 'dashboard', to: 'swagger'},
    {from: 'dashboard', to: 'graphql'},
  ],
};
