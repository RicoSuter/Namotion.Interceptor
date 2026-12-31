import {makeScene2D} from '@revideo/2d';
import {all, chain, delay, sequence, Vector2} from '@revideo/core';
import {Arrow} from '../../../theme/components/Arrow';
import {Camera} from '../../../theme/components/Camera';
import {ChapterCard} from '../../../theme/components/ChapterCard';
import {waitForFonts} from '../../../theme/fonts';
import {arrive, leave, toLocal, travel} from '../../../theme/motion';
import {Narrator} from '../../../theme/narrator';
import {moveEasing} from '../../../theme/style';
import {useTiming} from '../../../theme/variables';
import {packageFlow, packageSteps, roadmapPackages} from '../diagrams/packages';
import {buildPackages, glowBehind, labelCard, overlayEdge, packageDiagram, pillAt} from './helpers';

export default makeScene2D('libraries', function* (view) {
  yield* waitForFonts();
  const narrator = new Narrator(view, useTiming());
  const camera = new Camera({});
  view.add(camera);

  const card = new ChapterCard({title: 'The packages'});
  view.add(card);

  const diagram = packageDiagram({y: 60, scale: 0.95});
  const {flow, generatorArrow} = diagram;
  camera.add(flow);
  yield* buildPackages(diagram);
  const point = (id: string) => toLocal(camera, flow.node(id).absolutePosition());
  // Start close to the core, where the stack begins; the chapter card covers this setup.
  camera.scale(1.3);
  camera.position(new Vector2(95, 330).scale(-1.3));
  yield* narrator.beat('libraries-title', card.enter());

  const compileTime = pillAt(camera, flow.node('generator').absolutePosition(), {text: 'compile time', color: 'blue'}, [0, -80]);
  yield* narrator.beat('libraries-core',
    card.exit(),
    delay(0.6, flow.reveal(packageSteps.core)),
    delay(3.2, flow.reveal(packageSteps.generator)),
    // Frames the pair once the generator joins the core.
    delay(2.8, camera.focusOnPoint(new Vector2(365, 330), {zoom: 1.22, duration: 1.6})),
    delay(3.9, arrive(compileTime)),
    delay(4.6, generatorArrow.grow(0.8)),
  );

  const changes = pillAt(camera, flow.node('tracking').absolutePosition(), {text: 'changes', color: 'green'}, [330, 0]);
  yield* narrator.beat('libraries-tracking',
    leave(compileTime, 0, -20),
    delay(0.3, flow.reveal(packageSteps.tracking)),
    delay(0.5, camera.focusOnPoint(new Vector2(235, 260), {zoom: 1.2, duration: 2.2})),
    delay(2.2, arrive(changes)),
  );
  compileTime.remove();

  yield* narrator.beat('libraries-middle',
    leave(changes, 0, -20),
    camera.focusOnPoint(new Vector2(95, 110), {zoom: 1.08, duration: 2}),
    delay(0.3, flow.reveal(packageSteps.validation)),
    delay(1.1, flow.reveal(packageSteps.registry)),
    delay(2, flow.reveal(packageSteps.hosting)),
  );
  changes.remove();

  // A broker and a device outside the stack, linked to the connectors that talk to them.
  const broker = labelCard('broker', 'neutral', {width: 180, height: 64});
  const device = labelCard('device', 'neutral', {width: 180, height: 64});
  camera.add(broker);
  camera.add(device);
  const mqtt = point('mqtt');
  const modbus = point('modbus');
  const nodeTop = 0.95 * 40;
  broker.position([mqtt.x, mqtt.y - 140]);
  device.position([modbus.x, modbus.y - 140]);
  const link = (fromY: number, toY: number, x: number) => ({p0: {x, y: fromY}, p1: {x, y: fromY + (toY - fromY) * 0.4}, p2: {x, y: toY - (toY - fromY) * 0.4}, p3: {x, y: toY}});
  const toMqtt = new Arrow({curve: link(mqtt.y - 108, mqtt.y - nodeTop - 6, mqtt.x)});
  const fromMqtt = new Arrow({curve: link(mqtt.y - nodeTop - 6, mqtt.y - 108, mqtt.x)});
  const toModbus = new Arrow({curve: link(modbus.y - 108, modbus.y - nodeTop - 6, modbus.x)});
  camera.add(toMqtt);
  camera.add(fromMqtt);
  camera.add(toModbus);
  yield* narrator.beat('libraries-connectors',
    camera.reset(1.6),
    delay(0.2, sequence(0.55,
      flow.reveal(packageSteps.connectors),
      flow.reveal(packageSteps.mqtt),
      flow.reveal(packageSteps.opcua),
      flow.reveal(packageSteps.websocket),
      flow.reveal(packageSteps.modbus),
    )),
    delay(4.4, chain(
      all(arrive(broker), arrive(device)),
      all(toMqtt.grow(0.5), fromMqtt.grow(0.5), toModbus.grow(0.5)),
      all(
        travel(camera, new Vector2(mqtt.x, mqtt.y - 108), new Vector2(mqtt.x, mqtt.y - nodeTop), 'pink', 0.6),
        travel(camera, new Vector2(modbus.x, modbus.y - 108), new Vector2(modbus.x, modbus.y - nodeTop), 'pink', 0.6),
      ),
      travel(camera, new Vector2(mqtt.x, mqtt.y - nodeTop), new Vector2(mqtt.x, mqtt.y - 108), 'pink', 0.6),
    )),
  );

  yield* narrator.beat('libraries-integrations',
    all(...[broker, device, toMqtt, fromMqtt, toModbus].map(node => node.opacity(0, 0.5, moveEasing))),
    delay(0.4, sequence(0.7,
      flow.reveal(packageSteps.aspnetcore),
      flow.reveal(packageSteps.blazor),
      flow.reveal(packageSteps.graphql),
      flow.reveal(packageSteps.mcp),
    )),
    delay(1, camera.focusOnPoint(new Vector2(0, 30), {zoom: 0.97, duration: 4})),
  );
  for (const node of [broker, device, toMqtt, fromMqtt, toModbus]) {
    node.remove();
  }

  // Two installs: a console tool needs only tracking, a gateway climbs to OPC UA.
  const consoleGlows = ['core', 'tracking'].map(id => glowBehind(flow, id, 'green'));
  const consoleEdge = overlayEdge(flow, 'tracking', 'core', 'green');
  const consoleTool = pillAt(camera, flow.node('tracking').absolutePosition(), {text: 'console tool', color: 'green'}, [370, 0]);
  const gatewayPath = ['core', 'tracking', 'registry', 'connectors', 'opcua'];
  const gatewayGlows = gatewayPath.map(id => glowBehind(flow, id, 'pink'));
  const gatewayEdges = [['tracking', 'core'], ['registry', 'tracking'], ['connectors', 'registry'], ['opcua', 'connectors']].map(([from, to]) => overlayEdge(flow, from, to, 'pink'));
  const gateway = pillAt(camera, flow.node('opcua').absolutePosition(), {text: 'gateway', color: 'pink'}, [0, -76]);
  yield* narrator.beat('libraries-layers',
    camera.reset(1),
    delay(0.4, all(...packageFlow.edges.map(edge => flow.pulse(edge.from, edge.to, 0.9)))),
    delay(2.3, all(consoleGlows[0].opacity(0.3, 0.4), consoleEdge.grow(0.5), delay(0.3, consoleGlows[1].opacity(0.3, 0.4)), delay(0.5, arrive(consoleTool)))),
    delay(4.4, all(...consoleGlows.map(glow => glow.opacity(0, 0.4)), consoleEdge.opacity(0, 0.4), leave(consoleTool, 0, -20))),
    delay(4.7, sequence(0.35, ...gatewayGlows.map((glow, index) => all(glow.opacity(0.3, 0.4), index > 0 ? gatewayEdges[index - 1].grow(0.4) : all())))),
    delay(6.6, arrive(gateway)),
  );
  consoleTool.remove();
  consoleEdge.remove();
  for (const glow of consoleGlows) {
    glow.remove();
  }

  // The roadmap: the packages this video uses stay bright.
  const roadmap = new Set<string>(roadmapPackages);
  const dimmed = packageFlow.nodes.filter(node => !roadmap.has(node.id)).map(node => flow.node(node.id));
  const dimmedEdges = packageFlow.edges.filter(edge => !roadmap.has(edge.from) || !roadmap.has(edge.to)).map(edge => flow.edge(edge.from, edge.to));
  const roadmapDuration = narrator.duration('libraries-roadmap');
  yield* narrator.beat('libraries-roadmap',
    all(...gatewayGlows.map(glow => glow.opacity(0, 0.5)), ...gatewayEdges.map(edge => edge.opacity(0, 0.5)), leave(gateway, 0, -20)),
    delay(0.3, all(...dimmed.map(node => node.opacity(0.25, 0.8, moveEasing)), ...dimmedEdges.map(edge => edge.opacity(0.2, 0.8, moveEasing)))),
    chain(
      camera.focusOnPoint(new Vector2(95, 250), {zoom: 1.12, duration: 1.4, clear: flow.boxes}),
      camera.focusOnPoint(new Vector2(0, 40), {zoom: 1.01, duration: roadmapDuration - 1.7, clear: flow.boxes}),
    ),
  );
});
