import {makeScene2D} from '@revideo/2d';
import {all, chain, delay, sequence, Vector2} from '@revideo/core';
import dashboardSource from '../sample/Dashboard/Program.cs?raw';
import {Camera} from '../../../theme/components/Camera';
import {ChapterCard} from '../../../theme/components/ChapterCard';
import {CodeCard} from '../../../theme/components/CodeCard';
import {FlowDiagram} from '../../../theme/components/FlowDiagram';
import {Pill} from '../../../theme/components/Pill';
import {waitForFonts} from '../../../theme/fonts';
import {arrive, leave, nudge, toLocal} from '../../../theme/motion';
import {Narrator} from '../../../theme/narrator';
import {extractRegion} from '../../../theme/regions';
import {enterEasing, moveEasing} from '../../../theme/style';
import {useTiming} from '../../../theme/variables';
import {architectureFlow, architectureSteps} from '../diagrams/architecture';
import {cutPoints, fullStackPoints, fullStackWindows, playRange} from './fullStack';
import {cardHeight, cardIn, labelCard, lineCount, lineOf, pillAt, reverseArrow} from './helpers';

const webApis = extractRegion(dashboardSource, 'WebApis');
const dashboardHost = extractRegion(dashboardSource, 'DashboardHost');

export default makeScene2D('web', function* (view) {
  yield* waitForFonts();
  const narrator = new Narrator(view, useTiming());
  const camera = new Camera({});
  view.add(camera);

  const card = new ChapterCard({title: 'Swagger UI and GraphQL'});
  view.add(card);
  yield* narrator.beat('web-title', card.enter());

  // The web setup above the architecture, which grows its two web nodes.
  const code = new CodeCard({fileName: 'Dashboard/Program.cs', width: 1460, height: cardHeight(lineCount(webApis), 26), codeFontSize: 26, y: -75, opacity: 0, scale: 0.94});
  camera.add(code);
  const flow = new FlowDiagram({definition: architectureFlow, y: 385, scale: 0.74});
  camera.add(flow);
  yield* flow.build();
  const sync = reverseArrow(flow, 'broker', 'dashboard');
  const mapApis = lineOf(webApis, 'MapSubjectWebApis');
  const openApi = lineOf(webApis, 'UseOpenApi');
  const swaggerUi = lineOf(webApis, 'UseSwaggerUi');
  // The GraphQL services chain starts on the first builder.Services line after the OpenAPI document.
  const graphQlServer = lineOf(webApis, 'builder.Services', lineOf(webApis, 'AddOpenApiDocument') + 1);
  const graphQlEnd = lineOf(webApis, 'AddSubjectGraphQL');
  const webSockets = lineOf(webApis, 'UseWebSockets');
  const mapGraphQl = lineOf(webApis, 'MapGraphQL');
  yield* narrator.beat('web-rest',
    card.exit(),
    delay(0.2, cardIn(code)),
    delay(0.4, code.show(webApis, 1.6)),
    delay(0.4, all(
      sequence(0.1, flow.reveal(architectureSteps.apps), flow.reveal(architectureSteps.simulator), flow.reveal(architectureSteps.broker), flow.reveal(architectureSteps.sync)),
      delay(0.6, sync.grow(0.6)),
    )),
    delay(2.4, code.focus(mapApis, mapApis, 0.5)),
    delay(4.4, code.focus(openApi, swaggerUi, 0.5)),
    delay(4.8, flow.reveal(architectureSteps.swagger)),
  );

  yield* narrator.beat('web-graphql',
    code.focus(graphQlServer, graphQlEnd, 0.5),
    delay(1.6, code.focus(webSockets, mapGraphQl, 0.5)),
    delay(1, flow.reveal(architectureSteps.graphql)),
  );

  // Both apps validate with the range declared on the shared class.
  const validation = lineOf(dashboardHost, 'WithDataAnnotationValidation');
  const boiler = labelCard('Boiler', 'pink', {width: 180, height: 72});
  camera.add(boiler);
  const machine = toLocal(camera, flow.node('machine').absolutePosition());
  const dashboard = toLocal(camera, flow.node('dashboard').absolutePosition());
  boiler.position(toLocal(camera, flow.node('simulator').absolutePosition()).add([-260, 0]));
  const ranges = [machine, dashboard].map(() => new Pill({text: '85 to 96 °C', color: 'cyan', size: 26, opacity: 0, position: boiler.position()}));
  for (const range of ranges) {
    camera.add(range);
  }
  yield* narrator.beat('web-validation',
    code.morph(dashboardHost, 1.2, 'Dashboard/Program.cs'),
    delay(1.4, code.focus(validation, validation, 0.5)),
    delay(3, arrive(boiler)),
    delay(3.8, all(...ranges.map((range, index) => delay(index * 0.5, chain(
      range.opacity(1, 0.3, enterEasing),
      range.position([machine, dashboard][index].add([0, -80]), 1.4, moveEasing),
      nudge(flow.node(index === 0 ? 'machine' : 'dashboard'), 1.08),
    ))))),
  );

  // The running dashboard: Swagger UI on the left, the GraphQL IDE on the right.
  const windows = fullStackWindows();
  camera.add(windows);
  yield windows.left;
  yield windows.right;
  const page = (side: 'left' | 'right', point: {x: number; y: number}, dy = 0) => () => windows.pagePoint(side === 'left' ? windows.left : windows.right, point.x, point.y + dy);
  const marks = {
    subscribed: windows.mark('subscribed'),
    get: windows.mark('get'),
    post: windows.mark('post'),
    execute: windows.mark('execute-95'),
    ready: windows.mark('ready-95'),
    invalid: windows.mark('execute-120'),
    rejected: windows.mark('rejected'),
  };
  // Clip time where each beat that plays the recording starts; the next beat's start is where it ends.
  // The demo's choreography: the stream runs for a while after 'subscribed', GET is expanded and executed shortly
  // before 'get' and stays open until 'post', the body is typed before 'post-open', the boiler climbs from
  // 'execute-95' to 'ready-95', and 120 is typed shortly before 'execute-120'.
  const streaming = marks.get - 1.5 - (marks.subscribed - 2);
  const [liveStart, subscriptionStart, getStart, postStart, executeStart, travelStart, streamStart, readyStart, invalidStart, rejectedStart] = cutPoints([
    marks.subscribed - 2,
    marks.subscribed - 2 + streaming * 0.39,
    marks.get - 1.5,
    // GET collapses right after 'post'; the GET beat ends while its response is still on screen.
    marks.post - 0.4,
    marks.execute - 1.2,
    marks.execute + 2,
    marks.execute + 2 + (marks.ready - 0.2 - marks.execute - 2) * 0.4,
    marks.ready - 0.2,
    marks.invalid - 1.6,
    marks.rejected - 0.2,
  ]);
  const cuts = {live: liveStart, subscription: subscriptionStart, get: getStart, post: postStart, execute: executeStart, travel: travelStart, stream: streamStart, ready: readyStart, invalid: invalidStart, rejected: rejectedStart};
  const live = narrator.duration('web-live');
  yield* narrator.beat('web-live',
    all(code.opacity(0, 0.5, moveEasing), flow.opacity(0, 0.5, moveEasing), boiler.opacity(0, 0.4), ...ranges.map(range => range.opacity(0, 0.4))),
    delay(0.3, windows.arrive()),
    playRange(windows, live, cuts.live, cuts.subscription),
    delay(1.6, camera.focusOn(page('left', fullStackPoints.endpoints), {zoom: 1.12, duration: live - 1.8, clear: windows.frames})),
  );
  code.remove();
  flow.remove();
  boiler.remove();
  for (const range of ranges) {
    range.remove();
  }

  const subscriptionPill = pillAt(camera, windows.pagePoint(windows.right, fullStackPoints.query.x, fullStackPoints.query.y), {text: 'subscription', color: 'blue'}, [0, -90]);
  const subscription = narrator.duration('web-subscription');
  yield* narrator.beat('web-subscription',
    playRange(windows, subscription, cuts.subscription, cuts.get),
    camera.focusOn(page('right', {x: 380, y: 400}), {zoom: 1.15, duration: 2, clear: windows.frames}),
    delay(2.2, arrive(subscriptionPill)),
    delay(4, camera.focusOn(page('right', fullStackPoints.status), {zoom: 1.2, duration: subscription - 4.2, clear: windows.frames})),
  );

  const wholeGraph = pillAt(camera, windows.pagePoint(windows.left, fullStackPoints.getTemperature.x, fullStackPoints.getTemperature.y), {text: 'whole graph', color: 'purple'}, [260, -60]);
  const get = narrator.duration('web-get');
  yield* narrator.beat('web-get',
    leave(subscriptionPill, 0, -20),
    playRange(windows, get, cuts.get, cuts.post),
    camera.focusOn(page('left', fullStackPoints.getEndpoint), {zoom: 1.15, duration: 1.6, clear: windows.frames}),
    delay(2.2, camera.focusOn(page('left', fullStackPoints.getTemperature), {zoom: 1.3, duration: get - 2.4, clear: windows.frames})),
    delay(3.4, arrive(wholeGraph)),
  );
  subscriptionPill.remove();

  const pathPill = pillAt(camera, windows.pagePoint(windows.left, fullStackPoints.belowBody.x, fullStackPoints.belowBody.y), {text: 'boiler.targetTemperature', code: true, color: 'pink'});
  const post = narrator.duration('web-post');
  yield* narrator.beat('web-post',
    leave(wholeGraph, 0, -20),
    playRange(windows, post, cuts.post, cuts.execute),
    camera.focusOn(page('left', fullStackPoints.postEndpoint), {zoom: 1.2, duration: 2, clear: windows.frames}),
    delay(3, camera.focusOn(page('left', fullStackPoints.requestBody), {zoom: 1.3, duration: 2, clear: windows.frames})),
    delay(4.2, arrive(pathPill)),
  );
  wholeGraph.remove();

  const execute = narrator.duration('web-execute');
  yield* narrator.beat('web-execute',
    leave(pathPill, 0, -20),
    playRange(windows, execute, cuts.execute, cuts.travel),
    camera.focusOn(page('left', fullStackPoints.execute), {zoom: 1.4, duration: execute - 0.4, clear: windows.frames}),
  );
  pathPill.remove();

  // The windows make room for the architecture, where the new target travels to the machine.
  const mini = new FlowDiagram({definition: architectureFlow, y: -250, scale: 0.75, opacity: 0});
  camera.add(mini);
  yield* mini.build();
  const miniSync = reverseArrow(mini, 'broker', 'dashboard');
  const above = (id: string) => toLocal(camera, mini.node(id).absolutePosition()).add([0, -80]);
  const target = new Pill({text: '95', code: true, color: 'pink', size: 30, opacity: 0, position: above('dashboard')});
  camera.add(target);
  const brokerStop = above('broker');
  const machineStop = above('machine');
  const travel = narrator.duration('web-travel');
  yield* narrator.beat('web-travel',
    playRange(windows, travel, cuts.travel, cuts.stream),
    camera.reset(0.9),
    all(windows.scale(0.55, 1, moveEasing), windows.y(250, 1, moveEasing)),
    delay(0.6, all(mini.opacity(1, 0.5, enterEasing), ...[0, 1, 2, 3, 4, 5].map(step => mini.reveal(step)), delay(0.3, miniSync.grow(0.5)))),
    delay(2.4, chain(
      arrive(target),
      target.position(brokerStop, 1.3, moveEasing),
      target.position(machineStop, 1.3, moveEasing),
      all(nudge(mini.node('machine'), 1.1), nudge(mini.node('simulator'), 1.1)),
    )),
  );

  const stream = narrator.duration('web-stream');
  yield* narrator.beat('web-stream',
    playRange(windows, stream, cuts.stream, cuts.ready),
    all(mini.opacity(0, 0.6, moveEasing), leave(target, 0, -20)),
    delay(0.3, all(windows.scale(1, 1, moveEasing), windows.y(60, 1, moveEasing))),
    delay(1.4, camera.focusOn(page('right', fullStackPoints.status, 80), {zoom: 1.25, duration: stream - 1.6, clear: windows.frames})),
  );
  mini.remove();
  target.remove();

  const readyPill = pillAt(camera, windows.pagePoint(windows.right, fullStackPoints.besideStatus.x, fullStackPoints.besideStatus.y), {text: 'Ready', color: 'green', size: 30});
  const ready = narrator.duration('web-ready');
  yield* narrator.beat('web-ready',
    playRange(windows, ready, cuts.ready, cuts.invalid),
    delay(0.6, arrive(readyPill)),
    delay(1.2, camera.focusOn(page('right', fullStackPoints.status), {zoom: 1.3, duration: ready - 1.4, clear: windows.frames})),
  );

  const invalid = narrator.duration('web-invalid');
  yield* narrator.beat('web-invalid',
    leave(readyPill, 0, -20),
    playRange(windows, invalid, cuts.invalid, cuts.rejected),
    camera.focusOn(page('left', fullStackPoints.requestBody), {zoom: 1.3, duration: invalid - 0.3, clear: windows.frames}),
  );
  readyPill.remove();

  const rejectedPill = pillAt(camera, windows.pagePoint(windows.left, fullStackPoints.rejection.x, fullStackPoints.rejection.y), {text: '85 to 96 °C', color: 'pink'}, [150, 70]);
  const rejected = narrator.duration('web-rejected');
  yield* narrator.beat('web-rejected',
    playRange(windows, rejected, cuts.rejected),
    camera.focusOn(page('left', fullStackPoints.rejection), {zoom: 1.3, duration: 1.4, clear: windows.frames}),
    delay(1.2, arrive(rejectedPill)),
    delay(rejected - 3, camera.focusOn(page('right', fullStackPoints.targetTemperature), {zoom: 1.15, duration: 2.8, clear: windows.frames})),
  );

  // The same pattern with other connectors: only the broker node changes.
  const other = new FlowDiagram({definition: architectureFlow, opacity: 0});
  camera.add(other);
  yield* other.build();
  const otherSync = reverseArrow(other, 'broker', 'dashboard');
  const otherDuration = narrator.duration('web-other');
  yield* narrator.beat('web-other',
    camera.reset(0.9),
    all(windows.opacity(0, 0.6, moveEasing), leave(rejectedPill, 0, -20)),
    delay(0.4, all(other.opacity(1, 0.6, enterEasing), ...[0, 1, 2, 3, 4, 5].map(step => other.reveal(step)), delay(0.3, otherSync.grow(0.5)))),
    delay(2.6, all(other.retext('broker', {label: 'OPC UA'}), nudge(other.node('broker'), 1.08))),
    delay(otherDuration - 3, all(other.retext('broker', {label: 'WebSocket'}), nudge(other.node('broker'), 1.08))),
    delay(1.4, camera.focusOnPoint(new Vector2(0, 0), {zoom: 1.06, duration: otherDuration - 1.6})),
  );
});
