import {makeScene2D, Rect} from '@revideo/2d';
import {all, chain, delay, sequence, Vector2} from '@revideo/core';
import boilerSource from '../../../domain/Coffee/Boiler.cs?raw';
import machineSource from '../../../domain/Coffee/CoffeeMachine.cs?raw';
import {Arrow} from '../../../theme/components/Arrow';
import {Camera} from '../../../theme/components/Camera';
import {ChapterCard} from '../../../theme/components/ChapterCard';
import {CodeCard} from '../../../theme/components/CodeCard';
import {FlowDiagram} from '../../../theme/components/FlowDiagram';
import {Terminal} from '../../../theme/components/Terminal';
import {waitForFonts} from '../../../theme/fonts';
import {arrive, leave, toLocal, travel} from '../../../theme/motion';
import {Narrator} from '../../../theme/narrator';
import {palette, type AccentColor} from '../../../theme/palette';
import {enterEasing, moveEasing} from '../../../theme/style';
import {useTerminal, useTiming} from '../../../theme/variables';
import {extractRegion} from '../../../theme/regions';
import {machineFlow} from '../diagrams/machine';
import {cardHeight, cardIn, lineCount, lineOf, pillAt} from './helpers';

const boiler = extractRegion(boilerSource, 'Boiler');
const isHot = extractRegion(boilerSource, 'IsHot');
const children = extractRegion(machineSource, 'Children');
const codeFontSize = 26;
/** Advance of one JetBrains Mono character at the code font size. */
const characterWidth = codeFontSize * 0.6;

export default makeScene2D('subject', function* (view) {
  yield* waitForFonts();
  const narrator = new Narrator(view, useTiming());
  const camera = new Camera({});
  view.add(camera);

  const card = new ChapterCard({title: 'A subject'});
  view.add(card);
  yield* narrator.beat('subject-title', card.enter());

  const terminal = new Terminal({transcript: useTerminal('install'), title: 'Terminal', width: 1720, opacity: 0, scale: 0.94});
  camera.add(terminal);
  yield* narrator.beat('subject-install',
    card.exit(),
    delay(0.2, cardIn(terminal)),
    // The later commands stream as output; the last one lights up so the install reads as three commands.
    delay(0.5, chain(terminal.run(narrator.duration('subject-install') - 1.5), terminal.highlight(/^\$ dotnet add package .*Tracking/, 'green', 0.5))),
  );

  // The boiler class, with callouts placed just after the end of the code lines they name.
  const code = new CodeCard({fileName: 'Boiler.cs', width: 1240, height: cardHeight(lineCount(boiler), codeFontSize), codeFontSize, x: -100, y: 50, opacity: 0, scale: 0.94});
  camera.add(code);
  const lines = boiler.split('\n');
  const textLeft = code.x() - code.width() / 2 + 40;
  const afterLine = (line: number, gap = 36) => new Vector2(textLeft + lines[line].length * characterWidth + gap, 0);
  const at = (line: number, gap = 36) => {
    const center = toLocal(camera, code.linesCenter(line));
    return new Vector2(afterLine(line, gap).x, center.y);
  };
  // A pill whose left edge sits just after the end of a code line.
  const callout = (text: string, color: AccentColor, line: number, gap = 36) => {
    const pill = pillAt(camera, Vector2.zero, {text, color});
    pill.offset([-1, 0]);
    pill.position(at(line, gap));
    return pill;
  };
  const attribute = lineOf(boiler, '[InterceptorSubject]');
  const partialLines = boiler.split('\n').map((line, index) => (line.includes('partial') ? index : -1)).filter(index => index >= 0);
  const temperature = lineOf(boiler, 'double Temperature');
  const range = lineOf(boiler, '[Range');
  const target = lineOf(boiler, 'double TargetTemperature');
  const derivedFrom = lineOf(boiler, isHot.split('\n')[0]);
  const derivedTo = derivedFrom + lineCount(isHot) - 1;
  const constructorStart = lineOf(boiler, 'public Boiler()');
  const constructorEnd = constructorStart + 4;
  const temperatureDefault = lineOf(boiler, 'Temperature = ', constructorStart);
  const targetDefault = lineOf(boiler, 'TargetTemperature = ', constructorStart);

  const classDuration = narrator.duration('subject-class');
  yield* narrator.beat('subject-class',
    all(terminal.opacity(0, 0.5, moveEasing), terminal.y(-200, 0.7, moveEasing)),
    delay(0.4, cardIn(code)),
    delay(0.6, code.show(boiler, 2.2)),
    delay(3.1, code.focus(attribute, attribute, 0.5)),
    delay(4.9, sequence((classDuration - 5.6) / partialLines.length, ...partialLines.map(line => code.focus(line, line, 0.4)))),
  );
  terminal.remove();

  // The generated half of every partial property, behind the card.
  const generated = new Rect({width: code.width(), height: code.height(), x: code.x(), y: code.y(), radius: 24, stroke: palette.secondaryText, lineWidth: 3, lineDash: [14, 12], opacity: 0});
  camera.insert(generated, 0);
  const declare = callout('you declare', 'blue', temperature);
  const generatedPill = pillAt(camera, Vector2.zero, {text: 'generated', color: 'purple'});
  generatedPill.position([code.x() + code.width() / 2 + 200, code.y()]);
  yield* narrator.beat('subject-partial',
    code.focus(temperature, temperature, 0.5),
    delay(0.4, arrive(declare)),
    delay(3, all(generated.opacity(1, 0.4, enterEasing), generated.x(code.x() + 400, 1.2, moveEasing))),
    delay(4, arrive(generatedPill)),
  );

  const measured = callout('measured', 'pink', temperature);
  const valid = callout('85 to 96 °C', 'cyan', target);
  const state = narrator.duration('subject-state');
  yield* narrator.beat('subject-state',
    leave(declare, 0, -20),
    all(generated.x(code.x(), 0.9, moveEasing), generated.opacity(0, 0.8, moveEasing), leave(generatedPill, 0, 0)),
    delay(0.6, arrive(measured)),
    delay(3.6, all(code.focus(range, target, 0.6), leave(measured, 0, -20), delay(0.4, arrive(valid)))),
    camera.focusOnPoint(new Vector2(-40, 50), {zoom: 1.02, duration: state - 0.2, clear: code}),
  );
  declare.remove();
  generated.remove();
  generatedPill.remove();
  measured.remove();

  // Arrows from the two properties the derived property reads, curving down into it on the right.
  const readArrow = (from: number) => {
    const start = at(from, 20);
    const end = at(derivedTo, 20);
    const bend = Math.max(start.x, end.x) + 120;
    return new Arrow({curve: {p0: {x: start.x, y: start.y}, p1: {x: bend, y: start.y}, p2: {x: bend, y: end.y}, p3: {x: end.x, y: end.y}}, color: palette.green, lineWidth: 3});
  };
  const fromTemperature = readArrow(temperature);
  const fromTarget = readArrow(target);
  camera.add(fromTemperature);
  camera.add(fromTarget);
  const derived = callout('derived', 'green', derivedTo, 200);
  yield* narrator.beat('subject-derived',
    leave(valid, 0, -20),
    code.focus(derivedFrom, derivedTo, 0.6),
    delay(0.6, arrive(derived)),
    delay(3.4, sequence(0.5, fromTemperature.grow(0.9), fromTarget.grow(0.9))),
  );
  valid.remove();

  const cold = callout('20 °C', 'blue', temperatureDefault);
  const warm = callout('93 °C', 'pink', targetDefault);
  yield* narrator.beat('subject-constructor',
    all(leave(derived, 0, -20), fromTemperature.opacity(0, 0.5), fromTarget.opacity(0, 0.5)),
    delay(0.2, code.focus(constructorStart, constructorEnd, 0.6)),
    camera.focusOnPoint(new Vector2(-60, 60), {zoom: 1.02, duration: 2.4, clear: code}),
    delay(5.6, arrive(cold)),
    delay(6.6, arrive(warm)),
  );
  derived.remove();
  fromTemperature.remove();
  fromTarget.remove();

  // The card shrinks into the boiler node of the machine's object graph.
  const tree = new FlowDiagram({definition: machineFlow, y: -190, scale: 0.85});
  camera.add(tree);
  yield* tree.build();
  const childrenCard = new CodeCard({fileName: 'CoffeeMachine.cs', width: 1240, height: cardHeight(lineCount(children), codeFontSize), codeFontSize, code: children, y: 300, opacity: 0});
  camera.add(childrenCard);
  const boilerNode = toLocal(camera, tree.node('boiler').absolutePosition());
  const graph = narrator.duration('subject-graph');
  yield* narrator.beat('subject-graph',
    camera.reset(1),
    all(leave(cold, 0, -20), leave(warm, 0, -20)),
    delay(0.2, all(code.position(boilerNode, 1, moveEasing), code.scale(0.15, 1, moveEasing), delay(0.6, code.opacity(0, 0.4, moveEasing)))),
    delay(0.9, tree.reveal(0)),
    delay(1.8, tree.reveal(1)),
    delay(2.6, all(childrenCard.opacity(1, 0.6, enterEasing), childrenCard.y(250, 0.8, moveEasing))),
    delay(graph - 3.6, sequence(0.6, tree.reveal(2), tree.reveal(3), tree.reveal(4), tree.reveal(5))),
  );
  code.remove();
  cold.remove();
  warm.remove();

  const machine = toLocal(camera, tree.node('machine').absolutePosition());
  const ready = pillAt(camera, Vector2.zero, {text: 'IsReady', color: 'purple', code: true});
  ready.position(machine.add([-330, 0]));
  const status = pillAt(camera, Vector2.zero, {text: 'Status', color: 'purple', code: true});
  status.position(machine.add([310, 0]));
  const boilerPoint = toLocal(camera, tree.node('boiler').absolutePosition());
  const tankPoint = toLocal(camera, tree.node('tank').absolutePosition());
  const graphDerived = narrator.duration('subject-graph-derived');
  yield* narrator.beat('subject-graph-derived',
    all(childrenCard.opacity(0, 0.8, moveEasing), childrenCard.y(300, 0.8, moveEasing)),
    delay(0.3, sequence(0.4, arrive(ready), arrive(status))),
    delay(2.2, chain(
      all(travel(camera, boilerPoint, ready.position(), 'pink', 0.9), travel(camera, tankPoint, ready.position(), 'cyan', 0.9)),
      all(travel(camera, boilerPoint, status.position(), 'pink', 0.9), travel(camera, tankPoint, status.position(), 'cyan', 0.9)),
    )),
    camera.focusOnPoint(new Vector2(0, -150), {zoom: 1.1, duration: graphDerived - 0.3, clear: tree.boxes}),
  );
});
