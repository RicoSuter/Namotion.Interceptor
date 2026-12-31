import {blur, makeScene2D, Node, Txt} from '@revideo/2d';
import {all, chain, delay, sequence, Vector2, type ThreadGenerator} from '@revideo/core';
import boilerSource from '../../../domain/Coffee/Boiler.cs?raw';
import machineSource from '../sample/Machine/Program.cs?raw';
import {Camera} from '../../../theme/components/Camera';
import {ChapterHeader} from '../../../theme/components/ChapterHeader';
import {CodeCard} from '../../../theme/components/CodeCard';
import {Pill} from '../../../theme/components/Pill';
import {waitForFonts} from '../../../theme/fonts';
import {arrive, nudge, toLocal} from '../../../theme/motion';
import {Narrator} from '../../../theme/narrator';
import {palette, type NodeColor} from '../../../theme/palette';
import {extractRegion} from '../../../theme/regions';
import {enterEasing, fonts, fontSize, moveEasing} from '../../../theme/style';
import {useTiming} from '../../../theme/variables';
import {fullStackPoints, fullStackWindows} from './fullStack';
import {cardHeight, labelCard, lineCount, lineOf, pillAt} from './helpers';

const boiler = extractRegion(boilerSource, 'Boiler');
const machineHost = extractRegion(machineSource, 'MachineHost');
const titleLetterSpacing = -3;

/** The library name as letters that rise in one by one, with a kicker above, like a chapter card title. */
function title(text: string, kicker: string): {node: Node; enter: () => ThreadGenerator; kicker: Txt} {
  const node = new Node({});
  const context = document.createElement('canvas').getContext('2d')!;
  context.font = `700 ${fontSize.title}px ${fonts.text}`;
  context.letterSpacing = `${titleLetterSpacing}px`;
  const widths = [...Array(text.length + 1).keys()].map(length => context.measureText(text.slice(0, length)).width);
  const left = -widths[widths.length - 1] / 2;
  const letters = [...text].map((letter, index) => {
    const txt = new Txt({
      text: letter, offset: [-1, 0], x: left + widths[index], y: 60, opacity: 0, fontFamily: fonts.text, fontWeight: 700,
      fontSize: fontSize.title, letterSpacing: titleLetterSpacing, fill: palette.text, filters: [blur(10)],
    });
    node.add(txt);
    return txt;
  });
  const kickerText = new Txt({
    text: kicker.toUpperCase(), y: -110, opacity: 0, fontFamily: fonts.text, fontWeight: 600, fontSize: fontSize.kicker,
    letterSpacing: 6, fill: palette.secondaryText,
  });
  node.add(kickerText);
  const enter = function* (): ThreadGenerator {
    yield* all(
      kickerText.opacity(1, 0.8, enterEasing),
      sequence(0.035, ...letters.map(letter => all(
        letter.opacity(1, 0.7, enterEasing), letter.y(0, 0.8, enterEasing), letter.filters.blur(0, 0.7, enterEasing),
      ))),
    );
  };
  return {node, enter, kicker: kickerText};
}

export default makeScene2D('hook', function* (view) {
  yield* waitForFonts();
  const narrator = new Narrator(view, useTiming());
  const camera = new Camera({});
  view.add(camera);
  // The title names the library itself, so the header stays hidden until the title leaves.
  const header = ChapterHeader.of(view)!;
  header.coverage(1);

  // The library name, then a small class under it.
  const name = title('Namotion.Interceptor', 'From a class to a live system');
  camera.add(name.node);
  const codeScale = 0.85;
  const code = new CodeCard({fileName: 'Boiler.cs', width: 1240, height: cardHeight(lineCount(boiler), 26), codeFontSize: 26, code: boiler, y: 110, opacity: 0, scale: codeScale * 0.92});
  camera.add(code);
  yield* narrator.beat('hook-name',
    name.enter(),
    delay(3.6, all(name.node.y(-370, 1.2, moveEasing), name.node.scale(0.5, 1.2, moveEasing), name.kicker.opacity(0, 0.6, moveEasing))),
    delay(4.3, all(code.opacity(1, 0.6, enterEasing), code.scale(codeScale, 0.8, enterEasing))),
    // A slow lean toward the class keeps the frame alive once the title has settled.
    delay(4.6, camera.focusOnPoint(new Vector2(0, 40), {zoom: 1.03, duration: narrator.duration('hook-name') - 4.8})),
  );

  // A new target value passes four stations, then fans out to the systems that listen.
  const target = lineOf(boiler, 'double TargetTemperature');
  const line = new Pill({text: boiler.split('\n')[target].trim(), code: true, size: 28, opacity: 0});
  camera.add(line);
  const linePosition = new Vector2(0, -280);
  const stationY = 80;
  const lane = stationY - 92;
  const stations: Array<{text: string; color: NodeColor; x: number}> = [
    {text: 'checked', color: 'cyan', x: -720},
    {text: 'stored', color: 'neutral', x: -360},
    {text: 'tracked', color: 'green', x: 0},
    {text: 'published', color: 'blue', x: 360},
  ];
  const stationCards = stations.map(station => {
    const card = labelCard(station.text, station.color, {x: station.x, y: stationY, width: 250, height: 84});
    camera.add(card);
    return card;
  });
  const targets = ['UI', 'MQTT', 'GraphQL'].map((text, index) => {
    const card = labelCard(text, 'blue', {x: 760, y: -90 + index * 170, width: 210, height: 76});
    camera.add(card);
    return card;
  });
  const value = new Pill({text: '95', code: true, color: 'pink', size: 32, opacity: 0, position: linePosition.add([0, 60])});
  const copies = targets.map(() => new Pill({text: '95', code: true, color: 'pink', size: 28, opacity: 0, position: [stations[3].x, lane]}));
  const isHot = new Pill({text: 'is hot: true', code: true, color: 'green', size: 28, opacity: 0, position: [stations[2].x, stationY + 110]});
  camera.add(value);
  for (const copy of copies) {
    camera.add(copy);
  }
  camera.add(isHot);
  // Words are spread about evenly over the line; the stations are named at these shares of the beat.
  const flow = narrator.duration('hook-flow');
  const named = [0.41, 0.49, 0.58, 0.66].map(share => share * flow);
  yield* narrator.beat('hook-flow',
    // The title has left before the header shows, so the two names never overlap.
    all(name.node.opacity(0, 0.35, moveEasing), name.node.y(-420, 0.5, moveEasing)),
    delay(0.4, header.coverage(0, 0.8, enterEasing)),
    code.focus(target, target, 0.4),
    delay(0.4, chain(
      (function* () {
        line.position(toLocal(camera, code.linesCenter(target)).add([-60, 0]));
      })(),
      // The lifted line fades in only once it has left the card, so the two never overlap.
      all(delay(0.35, line.opacity(1, 0.5, enterEasing)), line.position(linePosition, 1, moveEasing), code.opacity(0, 0.5, moveEasing)),
    )),
    delay(1.5, all(value.opacity(1, 0.3, enterEasing), value.position(linePosition.add([0, 70]), 0.4, enterEasing))),
    delay(named[0] - 1.1, value.position(new Vector2(stations[0].x, lane), 1.1, moveEasing)),
    ...stations.map((_, index) => delay(named[index], all(arrive(stationCards[index]), delay(0.2, nudge(value, 1.12))))),
    ...stations.slice(1).map((station, index) => delay(named[index + 1] - 0.45, value.position(new Vector2(station.x, lane), 0.45, moveEasing))),
    delay(named[2] - 0.5, arrive(isHot)),
    delay(named[2] + 0.2, all(isHot.retext('is hot: false', 0.5), isHot.recolor('pink', 0.5))),
    delay(named[3] + 0.4, sequence(0.12, ...targets.map(card => arrive(card)))),
    delay(named[3] + 0.6, all(
      value.opacity(0, 0.3),
      ...copies.map((copy, index) => chain(
        copy.opacity(1, 0.1),
        copy.position(new Vector2(targets[index].x() - 175, targets[index].y()), 0.8, moveEasing),
        all(copy.opacity(0, 0.3), nudge(targets[index], 1.1)),
      )),
    )),
    camera.focusOnPoint(new Vector2(30, 40), {zoom: 1.03, duration: flow - 0.3}),
  );

  // The stations fold into the few lines of context setup that switch them on.
  const host = new CodeCard({fileName: 'Machine/Program.cs', width: 1240, height: cardHeight(lineCount(machineHost), 26), codeFontSize: 26, code: machineHost, y: 60, opacity: 0, scale: 0.4});
  camera.add(host);
  const contextEnd = lineOf(machineHost, 'WithDataAnnotationValidation');
  const withCalls = [lineOf(machineHost, 'WithFullPropertyTracking'), lineOf(machineHost, 'WithRegistry'), contextEnd];
  const folded = [...stationCards, ...targets, line, isHot];
  const plumbing = narrator.duration('hook-plumbing');
  yield* narrator.beat('hook-plumbing',
    camera.reset(0.9),
    all(...folded.map(node => all(node.position(new Vector2(0, -150), 0.9, moveEasing), node.scale(0.3, 0.9, moveEasing), node.opacity(0, 0.8, moveEasing)))),
    delay(0.5, all(host.opacity(1, 0.5, enterEasing), host.scale(1, 0.9, enterEasing))),
    delay(1.4, host.focus(0, contextEnd, 0.5)),
    delay(1.6, camera.focusOnPoint(new Vector2(0, -150), {zoom: 1.25, duration: 1.4, clear: host})),
    delay(plumbing - 2.6, sequence(0.6, ...withCalls.map(lineIndex => host.focus(lineIndex, lineIndex, 0.4)))),
  );
  for (const node of [...folded, value, ...copies]) {
    node.remove();
  }

  // A preview of the finished system: one request in Swagger UI, the subscription streams back to Ready.
  const windows = fullStackWindows();
  camera.add(windows);
  yield windows.left;
  yield windows.right;
  const preview = narrator.duration('hook-preview');
  const ready = pillAt(camera, windows.pagePoint(windows.right, fullStackPoints.besideStatus.x, fullStackPoints.besideStatus.y), {text: 'Ready', color: 'green', size: 30});
  yield* narrator.beat('hook-preview',
    camera.reset(0.8),
    all(host.opacity(0, 0.5, moveEasing), host.scale(0.6, 0.6, moveEasing)),
    delay(0.3, windows.arrive()),
    windows.play(preview, {from: windows.mark('execute-95') - 0.6, to: windows.mark('ready-95') + 0.6}),
    delay(3, camera.focusOn(() => windows.pagePoint(windows.right, fullStackPoints.status.x, fullStackPoints.status.y + 80), {zoom: 1.2, duration: 2.4, clear: windows.frames})),
    delay(preview - 1.3, arrive(ready)),
  );
});
