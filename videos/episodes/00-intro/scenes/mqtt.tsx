import {Circle, Line, makeScene2D, Node, Rect, Txt} from '@revideo/2d';
import {all, chain, delay, sequence, Vector2} from '@revideo/core';
import dashboardSource from '../sample/Dashboard/Program.cs?raw';
import machineSource from '../sample/Machine/Program.cs?raw';
import {Arrow} from '../../../theme/components/Arrow';
import {Camera} from '../../../theme/components/Camera';
import {ChapterCard} from '../../../theme/components/ChapterCard';
import {CodeCard} from '../../../theme/components/CodeCard';
import {FlowDiagram} from '../../../theme/components/FlowDiagram';
import {Pill} from '../../../theme/components/Pill';
import {waitForFonts} from '../../../theme/fonts';
import {messageCurve} from '../../../theme/geometry';
import {arrive, leave, nudge, toLocal} from '../../../theme/motion';
import {Narrator} from '../../../theme/narrator';
import {palette} from '../../../theme/palette';
import {extractRegion} from '../../../theme/regions';
import {enterEasing, fonts, moveEasing, smallShadow} from '../../../theme/style';
import {useTiming} from '../../../theme/variables';
import {architectureFlow, architectureSteps} from '../diagrams/architecture';
import {fullMachineFlow} from '../diagrams/machine';
import {buildPackages, cardHeight, contextHalo, glowBehind, labelCard, lastLineOf, lineCount, lineOf, packageDiagram, pulseBack, revealAllPackages, reverseArrow} from './helpers';

const machineHost = extractRegion(machineSource, 'MachineHost');
const dashboardHost = extractRegion(dashboardSource, 'DashboardHost');

/** The machine's object graph as a small picture without labels: the machine above its five children. */
function miniTree(position: Vector2): Node {
  const tree = new Node({position, opacity: 0});
  const children = fullMachineFlow.nodes.filter(node => node.id !== 'machine');
  const spacing = 64;
  const left = -((children.length - 1) * spacing) / 2;
  children.forEach((child, index) => {
    tree.add(new Line({points: [[0, -30], [left + index * spacing, 30]], stroke: palette.edge, lineWidth: 3}));
  });
  tree.add(new Rect({y: -38, width: 84, height: 34, radius: 10, fill: palette.card, ...smallShadow}));
  tree.add(new Circle({y: -38, size: 14, fill: palette.purple}));
  children.forEach((child, index) => {
    tree.add(new Rect({x: left + index * spacing, y: 38, width: 50, height: 34, radius: 10, fill: palette.card, ...smallShadow}));
    tree.add(new Circle({x: left + index * spacing, y: 38, size: 12, fill: palette[child.color as 'pink']}));
  });
  return tree;
}

export default makeScene2D('mqtt', function* (view) {
  yield* waitForFonts();
  const narrator = new Narrator(view, useTiming());
  const camera = new Camera({});
  view.add(camera);

  const card = new ChapterCard({title: 'Sharing over MQTT'});
  view.add(card);
  yield* narrator.beat('mqtt-title', card.enter());

  // The map: what is done, and the climb ahead.
  const diagram = packageDiagram({y: 60, scale: 0.95});
  camera.add(diagram.flow);
  yield* buildPackages(diagram);
  const map = diagram.flow;
  const done = ['core', 'generator', 'tracking'].map(id => glowBehind(map, id, 'green'));
  const at = (id: string) => toLocal(camera, map.node(id).absolutePosition());
  // The marker rides just above the node it stands on, so it never covers a label.
  const above = (id: string) => at(id).add([0, -60]);
  const marker = new Circle({size: 22, fill: palette.text, opacity: 0, position: above('tracking'), shadowColor: 'rgba(255, 255, 255, 0.35)', shadowBlur: 20});
  camera.add(marker);
  const climb = ['registry', 'connectors', 'mqtt', 'aspnetcore', 'graphql'];
  yield* narrator.beat('mqtt-map',
    card.exit(),
    delay(0.2, revealAllPackages(diagram)),
    delay(1.6, sequence(0.2, ...done.map(glow => glow.opacity(0.35, 0.6, enterEasing)))),
    delay(3, chain(
      marker.opacity(0.9, 0.3),
      ...climb.map(id => marker.position(above(id), 0.65, moveEasing)),
    )),
  );

  // A machine and a laptop, linked over the network.
  const device = labelCard('machine', 'purple', {width: 260, height: 90});
  const laptop = labelCard('laptop', 'green', {width: 260, height: 90});
  camera.add(device);
  camera.add(laptop);
  const link = new Arrow({curve: messageCurve(-220, 220, 0), dashed: true});
  const linkBack = new Arrow({curve: messageCurve(220, -220, 0)});
  const mqttLink = new Arrow({curve: messageCurve(-220, 220, 0)});
  const mqttPill = new Pill({text: 'MQTT', color: 'pink', size: 30, opacity: 0, y: -80});
  camera.add(link);
  camera.add(mqttLink);
  camera.add(linkBack);
  camera.add(mqttPill);
  yield* narrator.beat('mqtt-why',
    all(map.opacity(0, 0.7, moveEasing), marker.opacity(0, 0.5), camera.reset(0.8)),
    delay(0.6, all(arrive(device), arrive(laptop))),
    delay(0.9, all(device.x(-350, 1.2, moveEasing), laptop.x(350, 1.2, moveEasing))),
    delay(2.4, link.grow(0.9)),
    delay(5.2, chain(all(link.opacity(0, 0.4), mqttLink.grow(0.6), linkBack.grow(0.6)), arrive(mqttPill))),
  );
  map.remove();
  marker.remove();

  // The devices become the two apps of the sample.
  // Shifted right so the nodes this chapter shows are centered; the web nodes on the right come in the next chapter.
  const flow = new FlowDiagram({definition: architectureFlow, x: 115});
  camera.add(flow);
  yield* flow.build();
  const point = (id: string) => toLocal(camera, flow.node(id).absolutePosition());
  yield* narrator.beat('mqtt-architecture',
    all(device.position(point('machine'), 0.9, moveEasing), laptop.position(point('dashboard'), 0.9, moveEasing)),
    all(mqttLink.opacity(0, 0.5), linkBack.opacity(0, 0.5), leave(mqttPill, 0, -20)),
    delay(0.7, all(flow.reveal(architectureSteps.apps), device.opacity(0, 0.4), laptop.opacity(0, 0.4))),
    delay(3.4, flow.reveal(architectureSteps.simulator)),
  );
  for (const node of [device, laptop, link, linkBack, mqttLink, mqttPill]) {
    node.remove();
  }

  // The machine app opens into its host setup.
  const host = new CodeCard({fileName: 'Machine/Program.cs', width: 1240, height: cardHeight(lineCount(machineHost), 26), codeFontSize: 26, code: machineHost, y: 70, opacity: 0});
  camera.add(host);
  const contextEnd = lineOf(machineHost, 'new CoffeeMachine(context)');
  const hosted = lineOf(machineHost, 'AddHostedService');
  const serverStart = lineOf(machineHost, 'AddMqttSubjectServer');
  const serverEnd = lastLineOf(machineHost, '});');
  const port = lineOf(machineHost, 'BrokerPort');
  const mapper = lineOf(machineHost, 'Mapper');
  const machinePoint = point('machine');
  const open = function* (code: CodeCard, from: Vector2) {
    code.position(from);
    code.scale(0.18);
    yield* all(code.opacity(1, 0.5, enterEasing), code.position(new Vector2(0, 70), 1, moveEasing), code.scale(1, 1, moveEasing));
  };
  const close = function* (code: CodeCard, to: Vector2) {
    yield* all(code.position(to, 0.9, moveEasing), code.scale(0.18, 0.9, moveEasing), delay(0.4, code.opacity(0, 0.5, moveEasing)));
  };
  yield* narrator.beat('mqtt-machine-host',
    camera.focusOn(flow.node('machine'), {zoom: 1.35, duration: 1.2}),
    delay(1.3, all(camera.reset(1), flow.opacity(0, 0.8, moveEasing), open(host, machinePoint))),
    delay(2.6, host.focus(0, contextEnd, 0.6)),
  );

  const simulatorPill = new Pill({text: 'simulator', size: 26, opacity: 0});
  camera.add(simulatorPill);
  simulatorPill.offset([-1, 0]);
  const lineEnd = (code: CodeCard, line: number, gap = 40) => {
    const center = toLocal(camera, code.linesCenter(line));
    return new Vector2(code.x() - code.width() / 2 + 40 + code.code.parsed().split('\n')[line].length * 15.6 + gap, center.y);
  };
  simulatorPill.position(lineEnd(host, hosted));
  yield* narrator.beat('mqtt-simulator',
    host.focus(hosted, hosted, 0.6),
    delay(1.2, arrive(simulatorPill)),
    delay(2.4, nudge(simulatorPill, 1.08)),
  );

  const portPill = new Pill({text: 'port 5302', color: 'pink', size: 26, opacity: 0});
  const topicPill = new Pill({text: 'Boiler/TargetTemperature', code: true, color: 'pink', size: 26, opacity: 0});
  for (const pill of [portPill, topicPill]) {
    pill.offset([-1, 0]);
    camera.add(pill);
  }
  yield* narrator.beat('mqtt-server',
    leave(simulatorPill, 0, -20),
    host.focus(serverStart, serverEnd, 0.6),
    delay(0.1, (function* () {
      portPill.position(lineEnd(host, port));
      topicPill.position(lineEnd(host, mapper + 1));
    })()),
    delay(3, arrive(portPill)),
    delay(5.6, arrive(topicPill)),
    delay(7.2, all(close(host, machinePoint), leave(portPill, 0, -20), leave(topicPill, 0, -20), flow.opacity(1, 0.8, enterEasing))),
    delay(8.1, flow.reveal(architectureSteps.broker)),
  );
  host.remove();
  simulatorPill.remove();
  portPill.remove();
  topicPill.remove();

  // The registry gives the connector a topic for every property.
  const broker = point('broker');
  const topics = new Rect({layout: true, direction: 'column', gap: 6, padding: [20, 28], radius: 20, fill: palette.card, position: broker.add([0, 250]), opacity: 0, scale: 0.8, ...smallShadow});
  for (const topic of ['Boiler/Temperature', 'Boiler/TargetTemperature', 'Status']) {
    topics.add(new Txt({text: topic, fontFamily: fonts.code, fontSize: 26, fill: palette.text}));
  }
  camera.add(topics);
  const fan = new Arrow({curve: {p0: {x: broker.x, y: broker.y + 50}, p1: {x: broker.x, y: broker.y + 100}, p2: {x: broker.x, y: broker.y + 110}, p3: {x: broker.x, y: broker.y + 150}}});
  camera.add(fan);
  const registry = new Pill({text: 'registry', color: 'purple', size: 26, opacity: 0, position: broker.add([260, 120])});
  camera.add(registry);
  yield* narrator.beat('mqtt-registry',
    fan.grow(0.5),
    delay(0.3, all(topics.opacity(1, 0.5, enterEasing), topics.scale(1, 0.6, enterEasing))),
    delay(1, arrive(registry)),
    delay(narrator.duration('mqtt-registry') - 1.2, all(topics.opacity(0, 0.6, moveEasing), topics.scale(0.8, 0.6, moveEasing), fan.opacity(0, 0.5), leave(registry, 0, -20))),
  );
  topics.remove();
  fan.remove();
  registry.remove();

  // A server publishes a model that lives here; a source feeds a model whose truth lives elsewhere.
  const dashboardPoint = point('dashboard');
  const server = new Pill({text: 'server', color: 'purple', size: 28, opacity: 0, position: machinePoint.add([0, -170])});
  const source = new Pill({text: 'source', color: 'green', size: 28, opacity: 0, position: dashboardPoint.add([0, -170])});
  const outward = new Arrow({curve: {p0: {x: machinePoint.x, y: machinePoint.y - 52}, p1: {x: machinePoint.x, y: machinePoint.y - 90}, p2: {x: machinePoint.x, y: machinePoint.y - 100}, p3: {x: machinePoint.x, y: machinePoint.y - 136}}, color: palette.purple});
  const inward = new Arrow({curve: {p0: {x: dashboardPoint.x, y: dashboardPoint.y - 136}, p1: {x: dashboardPoint.x, y: dashboardPoint.y - 100}, p2: {x: dashboardPoint.x, y: dashboardPoint.y - 90}, p3: {x: dashboardPoint.x, y: dashboardPoint.y - 52}}, color: palette.green});
  for (const node of [server, source, outward, inward]) {
    camera.add(node);
  }
  yield* narrator.beat('mqtt-server-source',
    camera.focusOnPoint(new Vector2(0, -50), {zoom: 1.06, duration: 2, clear: flow.boxes}),
    delay(0.6, all(arrive(server), delay(0.3, outward.grow(0.6)))),
    delay(4.2, all(arrive(source), delay(0.3, inward.grow(0.6)))),
  );

  // The dashboard app opens into its host setup with the client source.
  const dashboard = new CodeCard({fileName: 'Dashboard/Program.cs', width: 1240, height: cardHeight(lineCount(dashboardHost), 26), codeFontSize: 26, code: dashboardHost, y: 70, opacity: 0});
  camera.add(dashboard);
  const clientStart = lineOf(dashboardHost, 'AddMqttSubjectClientSource');
  const clientEnd = lastLineOf(dashboardHost, '});');
  const sync = reverseArrow(flow, 'broker', 'dashboard');
  const dashboardDuration = narrator.duration('mqtt-dashboard');
  yield* narrator.beat('mqtt-dashboard',
    camera.reset(0.8),
    all(...[server, source, outward, inward].map(node => node.opacity(0, 0.5, moveEasing))),
    delay(0.3, all(flow.opacity(0, 0.6, moveEasing), open(dashboard, dashboardPoint))),
    delay(1.2, dashboard.focus(clientStart, clientEnd, 0.6)),
    delay(dashboardDuration - 3.6, all(close(dashboard, dashboardPoint), flow.opacity(1, 0.8, enterEasing))),
    delay(dashboardDuration - 2.6, all(flow.reveal(architectureSteps.sync), delay(0.25, sync.grow(0.65)))),
    delay(dashboardDuration - 1.5, all(flow.pulse('broker', 'dashboard', 0.8), pulseBack(flow, 'broker', 'dashboard', 'pink', 0.8))),
  );
  dashboard.remove();
  for (const node of [server, source, outward, inward]) {
    node.remove();
  }

  // The same class in both apps, each with its own context.
  const machineTree = miniTree(machinePoint.add([0, 200]));
  const dashboardTree = miniTree(dashboardPoint.add([0, 200]));
  const machineHalo = contextHalo(400, 170, {x: machinePoint.x, y: machinePoint.y + 200});
  const dashboardHalo = contextHalo(400, 170, {x: dashboardPoint.x, y: dashboardPoint.y + 200});
  for (const node of [machineHalo, dashboardHalo, machineTree, dashboardTree]) {
    camera.add(node);
  }
  const sameClass = narrator.duration('mqtt-same-class');
  yield* narrator.beat('mqtt-same-class',
    sequence(0.4, all(machineTree.opacity(1, 0.6, enterEasing), nudge(machineTree, 1.1)), all(dashboardTree.opacity(1, 0.6, enterEasing), nudge(dashboardTree, 1.1))),
    delay(3.4, all(machineHalo.opacity(0.16, 1, enterEasing), dashboardHalo.opacity(0.16, 1, enterEasing))),
    camera.focusOnPoint(new Vector2(0, 100), {zoom: 1.08, duration: sameClass - 0.3, clear: flow.boxes}),
  );

  // Writes are local first: the dashboard's copy changes at once, then the change travels to the machine.
  const local = new Pill({text: '95', code: true, color: 'pink', size: 28, opacity: 0, position: dashboardPoint.add([250, 280])});
  camera.add(local);
  // The change rides above the nodes, from the dashboard over the broker to the machine.
  const lane = new Vector2(0, -90);
  const travelling = new Pill({text: '95', code: true, color: 'pink', size: 28, opacity: 0, position: dashboardPoint.add(lane)});
  camera.add(travelling);
  yield* narrator.beat('mqtt-local-first',
    chain(
      all(arrive(local), local.position(dashboardPoint.add([250, 200]), 0.6, moveEasing)),
      nudge(dashboardTree, 1.12),
    ),
    delay(3.2, chain(
      travelling.opacity(1, 0.3, enterEasing),
      travelling.position(broker.add(lane), 1.1, moveEasing),
      travelling.position(machinePoint.add(lane), 1.1, moveEasing),
      all(travelling.position(machinePoint.add([0, 160]), 0.7, moveEasing), travelling.opacity(0, 0.7, moveEasing)),
      nudge(machineTree, 1.12),
    )),
  );
});
