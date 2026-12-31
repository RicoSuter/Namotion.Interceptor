import {makeScene2D} from '@revideo/2d';
import {all, chain, delay, sequence, Vector2} from '@revideo/core';
import programSource from '../sample/Basics/Program.cs?raw';
import {Camera} from '../../../theme/components/Camera';
import {ChapterCard} from '../../../theme/components/ChapterCard';
import {CodeCard} from '../../../theme/components/CodeCard';
import {FlowDiagram} from '../../../theme/components/FlowDiagram';
import {Pill} from '../../../theme/components/Pill';
import {Terminal} from '../../../theme/components/Terminal';
import {waitForFonts} from '../../../theme/fonts';
import {arrive, leave, nudge, toLocal} from '../../../theme/motion';
import {Narrator} from '../../../theme/narrator';
import {extractRegion} from '../../../theme/regions';
import {enterEasing, moveEasing} from '../../../theme/style';
import {parseTranscript} from '../../../theme/terminalTranscript';
import {useTerminal, useTiming} from '../../../theme/variables';
import {dependencyFlow} from '../diagrams/dependencies';
import {cardHeight, cardIn, flash, lineCount, lineOf, pillAt} from './helpers';

const changeObservable = extractRegion(programSource, 'ChangeObservable');
const raiseTarget = extractRegion(programSource, 'RaiseTarget');

/** Lines of the tracking capture the beats stream to and highlight, in output order. */
const output = {
  hot: /Boiler\.IsHot/,
  status: /CoffeeMachine\.Status.*→ Ready/,
  state: /CoffeeMachine\.State/,
  ready: /CoffeeMachine\.IsReady/,
  cooled: /Boiler\.IsHot/,
} as const;

export default makeScene2D('tracking', function* (view) {
  yield* waitForFonts();
  const narrator = new Narrator(view, useTiming());
  const camera = new Camera({});
  view.add(camera);

  const card = new ChapterCard({title: 'Tracking'});
  view.add(card);
  yield* narrator.beat('tracking-title', card.enter());

  const code = new CodeCard({fileName: 'Program.cs', width: 1240, height: cardHeight(lineCount(changeObservable)), y: 40, opacity: 0, scale: 0.94});
  camera.add(code);
  const subscribe = lineOf(changeObservable, '.Subscribe(');
  const observable = lineOf(changeObservable, 'GetPropertyChangeObservable');
  const printFrom = lineOf(changeObservable, 'var name');
  const printTo = lineOf(changeObservable, '{newValue}"');
  const lineRight = (line: number, characters: number) => toLocal(camera, code.linesCenter(line)).add([-620 + 40 + characters * 18 + 40, 0]);
  const lines = changeObservable.split('\n');
  yield* narrator.beat('tracking-subscribe',
    card.exit(),
    delay(0.3, cardIn(code)),
    delay(0.5, code.show(changeObservable, 2.4)),
    delay(3.4, code.focus(observable, subscribe, 0.6)),
  );
  // Placed after the card has settled at full size.
  const oneStream = pillAt(camera, Vector2.zero, {text: 'one stream', color: 'green'});
  oneStream.offset([-1, 0]);
  oneStream.position(lineRight(subscribe, lines[subscribe].length));
  yield* narrator.beat('tracking-change',
    arrive(oneStream),
    delay(1, all(code.focus(printFrom, printTo, 0.6), leave(oneStream, 0, -20))),
    delay(1, camera.focusOnPoint(toLocal(camera, code.linesCenter(printFrom, printTo)), {zoom: 1.15, duration: 2.6, clear: code})),
  );
  oneStream.remove();

  const immediate = pillAt(camera, Vector2.zero, {text: 'immediate', color: 'orange'});
  immediate.offset([-1, 0]);
  immediate.position(lineRight(observable, lines[observable].length));
  const delivery = narrator.duration('tracking-delivery');
  yield* narrator.beat('tracking-delivery',
    code.focus(observable, observable, 0.6),
    camera.focusOnPoint(new Vector2(-60, 0), {zoom: 1.1, duration: 1.4, clear: code}),
    delay(1.6, camera.focusOnPoint(new Vector2(60, -20), {zoom: 1.14, duration: delivery - 1.8, clear: code})),
    delay(4.4, arrive(immediate)),
  );

  // The sample runs; its changes stream into a terminal on the right.
  const transcript = useTerminal('tracking');
  const terminal = new Terminal({transcript, title: 'Basics', width: 1060, x: 140, opacity: 0, scale: 0.94});
  // The run stops on the line before the boiler turns hot, which the next beat streams.
  const printed = parseTranscript(transcript).output;
  const beforeHot = printed[printed.findIndex(line => output.hot.test(line)) - 1];
  camera.add(terminal);
  const run = narrator.duration('tracking-run');
  yield* narrator.beat('tracking-run',
    camera.reset(1.2),
    all(leave(immediate, 0, -20), code.unfocus(0.6)),
    // The card slides out to the left while the terminal takes the middle; the next beat moves the terminal right.
    all(code.x(-900, 1.4, moveEasing), code.scale(0.62, 1.4, moveEasing), delay(0.4, code.opacity(0, 1.2, moveEasing))),
    delay(0.8, cardIn(terminal)),
    delay(1.1, terminal.run(run - 1.2, beforeHot)),
  );
  immediate.remove();

  // What the derived properties read, beside the terminal.
  const flow = new FlowDiagram({definition: dependencyFlow, x: -534, y: -40, scale: 0.74});
  camera.add(flow);
  yield* flow.build();
  yield* narrator.beat('tracking-hot',
    terminal.x(440, 1, moveEasing),
    delay(0.4, flow.reveal(0)),
    delay(0.4, chain(terminal.stream(0.6, output.hot), terminal.highlight(output.hot))),
    delay(2.8, chain(flow.pulse('temperature', 'isHot', 1), flow.pulse('target', 'isHot', 0.8))),
  );
  code.remove();

  const machinePill = new Pill({text: 'machine', color: 'purple', size: 32, opacity: 0});
  flow.add(machinePill);
  // A badge on the node's top edge.
  machinePill.position(flow.node('status').position().add([0, -56]));
  yield* narrator.beat('tracking-ripple',
    terminal.stream(1.2, output.status),
    delay(0.6, terminal.highlight(output.status, 'purple')),
    delay(1.2, flow.pulse('temperature', 'status', 1.1)),
    delay(2.6, arrive(machinePill)),
  );

  yield* narrator.beat('tracking-ready',
    leave(machinePill, 0, -20),
    terminal.stream(1.4, output.ready),
    delay(1, chain(
      all(flash(flow, 'state', 'purple'), terminal.highlight(output.state, 'purple')),
      all(flow.pulse('state', 'isReady', 1), delay(0.6, terminal.highlight(output.ready, 'purple'))),
    )),
  );
  machinePill.remove();

  // A status label in a user interface follows on its own.
  const label = new Pill({text: 'Heating 92 °C', color: 'orange', size: 34, opacity: 0, position: [-534, 330]});
  camera.add(label);
  yield* narrator.beat('tracking-ui',
    terminal.unhighlight(0.6),
    delay(0.5, arrive(label)),
    delay(3.4, all(flash(flow, 'status', 'green'), delay(0.3, all(label.retext('Ready', 0.6), label.recolor('green', 0.6))))),
    delay(5.6, nudge(label, 1.08)),
  );

  // Every evaluation records what it read; the reads run along the edges into the derived properties.
  const dependencies = narrator.duration('tracking-dependencies');
  yield* narrator.beat('tracking-dependencies',
    all(leave(label, 0, 20), terminal.opacity(0, 0.6, moveEasing), terminal.x(700, 0.8, moveEasing)),
    camera.reset(0.8),
    delay(0.3, all(flow.position(new Vector2(-30, 20), 1.2, moveEasing), flow.scale(1.05, 1.2, moveEasing))),
    delay(1.6, sequence(0.25, ...dependencyFlow.edges.map(edge => flow.pulse(edge.from, edge.to, 0.8)))),
    delay(1.4, camera.focusOnPoint(new Vector2(-60, 0), {zoom: 1.08, duration: dependencies - 1.6})),
  );
  label.remove();

  // Raising the target reverses the chain.
  const raise = new CodeCard({fileName: 'Program.cs', width: 720, height: cardHeight(lineCount(raiseTarget), 26), codeFontSize: 26, code: raiseTarget, x: -570, y: 330, opacity: 0});
  camera.add(raise);
  const notHot = new Pill({text: 'false', color: 'pink', size: 30, opacity: 0, code: true});
  flow.add(notHot);
  notHot.position(flow.node('isHot').position().add([0, -84]));
  yield* narrator.beat('tracking-reverse',
    camera.reset(0.8),
    all(flow.position(new Vector2(-534, -100), 1, moveEasing), flow.scale(0.74, 1, moveEasing)),
    delay(0.3, all(terminal.opacity(1, 0.6, enterEasing), terminal.x(440, 0.8, moveEasing))),
    delay(0.5, all(raise.opacity(1, 0.6, enterEasing), raise.y(300, 0.8, moveEasing))),
    delay(1.4, terminal.stream(narrator.duration('tracking-reverse') - 1.6)),
    delay(2, all(flow.pulse('target', 'isHot', 0.9), flow.pulse('target', 'status', 0.9), flow.pulse('target', 'isReady', 0.9))),
    delay(3.6, all(arrive(notHot), terminal.highlight(output.cooled, 'pink'))),
  );
});
