import {Circle, makeScene2D, Node, Rect, Txt} from '@revideo/2d';
import {all, chain, delay, sequence, Vector2, type ThreadGenerator} from '@revideo/core';
import boilerSource from '../../../domain/Coffee/Boiler.cs?raw';
import loggingSource from '../sample/Basics/LoggingInterceptor.cs?raw';
import programSource from '../sample/Basics/Program.cs?raw';
import {Arrow} from '../../../theme/components/Arrow';
import {Camera} from '../../../theme/components/Camera';
import {ChapterCard} from '../../../theme/components/ChapterCard';
import {CodeCard} from '../../../theme/components/CodeCard';
import {Pill} from '../../../theme/components/Pill';
import {Terminal} from '../../../theme/components/Terminal';
import {waitForFonts} from '../../../theme/fonts';
import {arrive, leave, nudge, toLocal} from '../../../theme/motion';
import {Narrator} from '../../../theme/narrator';
import {palette, type AccentColor} from '../../../theme/palette';
import {extractRegion} from '../../../theme/regions';
import {enterEasing, fonts, moveEasing} from '../../../theme/style';
import {useTerminal, useTiming} from '../../../theme/variables';
import {cardHeight, cardIn, labelCard, lineCount, lineOf} from './helpers';

const boiler = extractRegion(boilerSource, 'Boiler');
const logging = extractRegion(loggingSource, 'LoggingInterceptor');
const register = extractRegion(programSource, 'RegisterInterceptor');

/** Box of the layer in a slot of the write chain, from the outermost slot 0 inward; labels sit in the top band. */
function slotBox(slot: number): {left: number; right: number; top: number; bottom: number} {
  return {left: -700 + slot * 110, right: 700 - slot * 110, top: -330 + slot * 68, bottom: 300 - slot * 30};
}

const fieldBox = {left: -150, right: 150, top: 30, bottom: 160};
/** The row values travel along, through the left walls in and the right walls out. */
const pathY = (fieldBox.top + fieldBox.bottom) / 2;
const layerFills = ['#2c2c2e', '#353538', '#2c2c2e', '#353538', '#2c2c2e'];

interface Layer {
  rect: Rect;
  flash: Rect;
  dot: Circle;
  label: Txt;
}

/** Nested rounded layers around a field: an interceptor chain, outermost first. */
class LayerChain extends Node {
  public readonly layers: Layer[] = [];
  public readonly field: Rect;
  public readonly value: Txt;

  public constructor(labels: Array<string | null>, value: string, props: {x?: number; y?: number; scale?: number; slot?: (index: number) => ReturnType<typeof slotBox>; field?: typeof fieldBox; labelsBelow?: boolean}) {
    super({x: props.x ?? 0, y: props.y ?? 0, scale: props.scale ?? 1});
    const box = props.slot ?? slotBox;
    labels.forEach((text, index) => {
      const slot = box(index);
      const width = slot.right - slot.left;
      const height = slot.bottom - slot.top;
      const center = new Vector2((slot.left + slot.right) / 2, (slot.top + slot.bottom) / 2);
      const rect = new Rect({position: center, width, height, radius: 36, fill: layerFills[index], opacity: text === null ? 0 : 1, shadowColor: 'rgba(0, 0, 0, 0.35)', shadowBlur: 24, shadowOffsetY: 6});
      const flash = new Rect({position: center, width, height, radius: 36, fill: palette.secondaryText, opacity: 0});
      // A read chain mirrors the write chain, with its labels in the bottom band.
      const labelY = props.labelsBelow ? slot.bottom - 36 : slot.top + 36;
      const dot = new Circle({x: slot.left + 36, y: labelY, size: 16, fill: palette.secondaryText, opacity: text === null ? 0 : 1});
      const label = new Txt({x: slot.left + 58, y: labelY, offset: [-1, 0], text: text ?? '', fontFamily: fonts.text, fontWeight: 600, fontSize: 38, fill: palette.text, opacity: text === null ? 0 : 1});
      this.add(rect);
      this.add(flash);
      this.add(dot);
      this.add(label);
      this.layers.push({rect, flash, dot, label});
    });
    const fieldArea = props.field ?? fieldBox;
    this.field = new Rect({
      x: (fieldArea.left + fieldArea.right) / 2, y: (fieldArea.top + fieldArea.bottom) / 2,
      width: fieldArea.right - fieldArea.left, height: fieldArea.bottom - fieldArea.top, radius: 24, fill: palette.elevated,
      layout: true, direction: 'column', justifyContent: 'center', alignItems: 'center', gap: 2,
    });
    this.field.add(new Txt({text: 'field', fontFamily: fonts.text, fontWeight: 500, fontSize: 36, fill: palette.secondaryText}));
    this.value = new Txt({text: value, fontFamily: fonts.code, fontWeight: 600, fontSize: 44, fill: palette.text});
    this.field.add(this.value);
    this.add(this.field);
  }

  /** Inserts a layer into an empty slot: it grows into place and its label fades in. */
  public *addLayer(slot: number, text: string): ThreadGenerator {
    const layer = this.layers[slot];
    layer.label.text(text);
    layer.rect.scale(0.85);
    yield* all(
      layer.rect.opacity(1, 0.5, enterEasing), layer.rect.scale(1, 0.7, enterEasing),
      delay(0.3, all(layer.label.opacity(1, 0.5, enterEasing), layer.dot.opacity(1, 0.5, enterEasing))),
    );
  }

  /** Flashes the band of a layer in a color. */
  public *flashLayer(slot: number, color: string, strength = 0.35, duration = 0.8): ThreadGenerator {
    const flash = this.layers[slot].flash;
    flash.fill(color);
    yield* flash.opacity(strength, duration * 0.25, enterEasing).to(0, duration * 0.75, moveEasing);
  }

  /** Colors a layer's dot, marking the feature it belongs to. */
  public *mark(slot: number, color: AccentColor): ThreadGenerator {
    yield* all(this.layers[slot].dot.fill(palette[color], 0.5), nudge(this.layers[slot].dot, 1.5));
  }

  /** Left wall x of a slot, where a value enters it. */
  public wall(slot: number): number {
    return slotBox(slot).left;
  }
}

/** Moves a value pill along the chain's travel row to the given x, in the chain's space. */
function* ride(pill: Node, x: number, duration: number): ThreadGenerator {
  yield* pill.position(new Vector2(x, pathY), duration, moveEasing);
}

export default makeScene2D('hood', function* (view) {
  yield* waitForFonts();
  const narrator = new Narrator(view, useTiming());
  const camera = new Camera({});
  view.add(camera);

  const card = new ChapterCard({title: 'Under the hood'});
  view.add(card);
  yield* narrator.beat('hood-title', card.enter());

  // The target temperature line lifts out of the class and splits into its two generated halves.
  // Scaled so the code stays at 22 px on screen, leaving room above it for the halves of the line.
  const codeScale = 0.85;
  const code = new CodeCard({fileName: 'Boiler.cs', width: 1240, height: cardHeight(lineCount(boiler), 26), codeFontSize: 26, code: boiler, y: 140, opacity: 0, scale: codeScale * 0.94});
  camera.add(code);
  const target = lineOf(boiler, 'double TargetTemperature');
  const line = new Pill({text: boiler.split('\n')[target].trim(), code: true, size: 28, opacity: 0});
  camera.add(line);
  const getter = new Pill({text: 'getter', color: 'blue', size: 34, opacity: 0, position: [-260, -320]});
  const setter = new Pill({text: 'setter', color: 'pink', size: 34, opacity: 0, position: [260, -320]});
  camera.add(getter);
  camera.add(setter);
  yield* narrator.beat('hood-expand',
    card.exit(),
    delay(0.2, all(code.opacity(1, 0.5, enterEasing), code.scale(codeScale, 0.6, enterEasing))),
    delay(1, code.focus(target, target, 0.6)),
    delay(1.6, chain(
      (function* () {
        line.position(toLocal(camera, code.linesCenter(target)).add([-90, 0]));
      })(),
      all(line.opacity(1, 0.4, enterEasing), line.position(new Vector2(0, -320), 1.2, moveEasing)),
    )),
    delay(4.4, all(line.opacity(0, 0.5, moveEasing), line.scale(0.8, 0.5, moveEasing))),
    delay(4.5, all(arrive(getter), arrive(setter))),
  );
  line.remove();

  // The setter opens into the write chain: nested interceptors around the field.
  const writeChain = new LayerChain(['equality check', 'validation', 'derived properties', 'change events', null], '93', {x: -60, y: 60});
  camera.add(writeChain);
  for (const layer of writeChain.layers) {
    layer.rect.opacity(0);
    layer.label.opacity(0);
    layer.dot.opacity(0);
  }
  writeChain.field.opacity(0);
  const outer = writeChain.layers[0].rect;
  const outerSize = outer.size();
  const outerPosition = outer.position();
  const changing = new Pill({text: 'OnTargetTemperatureChanging', code: true, color: 'orange', size: 26, opacity: 0, position: [-520, -340]});
  camera.add(changing);
  const value = new Pill({text: '95', code: true, color: 'pink', size: 30, opacity: 0});
  writeChain.add(value);
  value.position(new Vector2(-840, pathY));
  yield* narrator.beat('hood-setter',
    all(code.opacity(0, 0.6, moveEasing), leave(getter, 0, -20)),
    chain(
      (function* () {
        outer.size(setter.size());
        outer.position(toLocal(writeChain, setter.absolutePosition()));
        outer.opacity(1);
        // The setter fades on top of the layer that grows out of it.
        setter.moveToTop();
      })(),
      all(outer.size(outerSize, 1.1, moveEasing), outer.position(outerPosition, 1.1, moveEasing), setter.opacity(0, 0.4, moveEasing)),
      all(
        sequence(0.15, ...writeChain.layers.slice(1, 4).map(layer => layer.rect.opacity(1, 0.4, enterEasing))),
        writeChain.field.opacity(1, 0.6, enterEasing),
        sequence(0.15, ...writeChain.layers.slice(0, 4).map(layer => all(layer.label.opacity(1, 0.4, enterEasing), layer.dot.opacity(1, 0.4, enterEasing)))),
      ),
    ),
    delay(3.4, arrive(changing)),
    delay(4.2, nudge(changing, 1.1)),
    delay(4.6, all(value.opacity(1, 0.3, enterEasing), ride(value, writeChain.wall(0) + 50, 1.4))),
  );
  code.remove();
  getter.remove();
  setter.remove();

  // The value rides inward through every layer to the field, then back out.
  const inward = [1, 2, 3].map(slot => writeChain.wall(slot) + 50);
  yield* narrator.beat('hood-chain',
    leave(changing, 0, -20),
    chain(
      ...inward.map((x, index) => all(ride(value, x, 0.55), delay(0.05, writeChain.flashLayer(index + 1, palette.pink, 0.25, 0.5)))),
      ride(value, 0, 0.7),
      all(writeChain.value.opacity(0, 0.15).do(() => writeChain.value.text('95')).to(1, 0.25), nudge(writeChain.field, 1.08)),
      ...[3, 2, 1, 0].map(slot => all(ride(value, -slotBox(slot).left - 50, 0.5), delay(0.05, writeChain.flashLayer(slot, palette.pink, 0.2, 0.45)))),
    ),
    camera.focusOnPoint(new Vector2(-60, 60), {zoom: 1.04, duration: narrator.duration('hood-chain') - 0.3}),
  );
  changing.remove();

  // After the chain: the changed hook and the event that UI bindings listen to.
  const changed = new Pill({text: 'OnTargetTemperatureChanged', code: true, color: 'orange', size: 26, opacity: 0, position: [420, -340]});
  // Right of the chain, between its exit and a small UI that listens.
  const propertyChanged = new Pill({text: 'PropertyChanged', code: true, color: 'green', size: 26, opacity: 0, position: [800, 250]});
  const ui = labelCard('UI', 'green', {x: 800, y: 450, width: 160, height: 72});
  camera.add(changed);
  camera.add(propertyChanged);
  camera.add(ui);
  yield* narrator.beat('hood-after',
    camera.reset(0.8),
    all(ride(value, 900, 0.9), value.opacity(0, 0.9, moveEasing)),
    delay(0.6, arrive(changed)),
    delay(2.6, all(arrive(ui), arrive(propertyChanged))),
    delay(3.4, propertyChanged.position(new Vector2(800, 360), 1.2, moveEasing)),
    delay(4.6, nudge(ui, 1.1)),
  );

  // Writing the same value again stops at the equality check.
  const again = new Pill({text: '95', code: true, color: 'pink', size: 30, opacity: 0, position: [-840, pathY]});
  writeChain.add(again);
  yield* narrator.beat('hood-equality',
    all(leave(changed, 0, -20), leave(propertyChanged, 0, -20), leave(ui, 0, 20)),
    delay(0.4, all(again.opacity(1, 0.3, enterEasing), ride(again, writeChain.wall(0) + 50, 1.2))),
    delay(2.2, chain(ride(again, writeChain.wall(1) - 40, 0.6), all(writeChain.flashLayer(0, palette.secondaryText, 0.4), nudge(again, 1.15)))),
    camera.focusOnPoint(new Vector2(-200, 60), {zoom: 1.08, duration: 3, clear: writeChain.layers[0].rect}),
    delay(6, again.opacity(0, 0.6, moveEasing)),
  );
  changed.remove();
  propertyChanged.remove();
  ui.remove();
  again.remove();

  // Validation stops an out-of-range value before the field changes.
  const invalid = new Pill({text: '120', code: true, color: 'pink', size: 30, opacity: 0, position: [-840, pathY]});
  writeChain.add(invalid);
  const range = new Pill({text: '85 to 96 °C', color: 'pink', size: 28, opacity: 0, position: [slotBox(1).left + 60, slotBox(0).bottom + 50]});
  writeChain.add(range);
  yield* narrator.beat('hood-validation',
    camera.focusOnPoint(new Vector2(-240, 60), {zoom: 1.08, duration: 1.6, clear: writeChain.layers[0].rect}),
    delay(1.6, chain(
      all(invalid.opacity(1, 0.3, enterEasing), ride(invalid, writeChain.wall(1) + 50, 1.4)),
      ride(invalid, writeChain.wall(2) - 40, 0.5),
      all(writeChain.flashLayer(1, palette.pink, 0.4), nudge(invalid, 1.15), delay(0.3, arrive(range))),
    )),
    delay(5.4, nudge(writeChain.field, 1.08)),
  );

  // Reads have their own chain, mirrored below the write chain; the derived properties layer records each read.
  const chainScale = 0.7;
  const readChain = new LayerChain(['derived properties'], '95', {
    x: 40, y: 300, scale: chainScale, labelsBelow: true,
    slot: () => ({left: -700, right: 700, top: -150, bottom: 170}),
    field: {left: -150, right: 150, top: -110, bottom: 20},
  });
  readChain.opacity(0);
  camera.add(readChain);
  const readPath = -45;
  const readValue = new Pill({text: '95', code: true, color: 'green', size: 36, opacity: 0, position: [0, readPath]});
  readChain.add(readValue);
  const recorded = new Pill({text: 'recorded', color: 'green', size: 36, opacity: 0, position: [330, 134]});
  readChain.add(recorded);
  const writeTag = new Pill({text: 'write', color: 'pink', size: 28, opacity: 0, position: [-620, -170]});
  const readTag = new Pill({text: 'read', color: 'green', size: 28, opacity: 0, position: [-620, 280]});
  camera.add(writeTag);
  camera.add(readTag);
  yield* narrator.beat('hood-reads',
    camera.reset(1),
    all(invalid.opacity(0, 0.5), leave(range, 0, -20)),
    delay(0.3, all(writeChain.scale(chainScale, 1.1, moveEasing), writeChain.position(new Vector2(40, -170), 1.1, moveEasing))),
    delay(1, all(readChain.opacity(1, 0.6, enterEasing), readChain.y(280, 0.8, moveEasing), arrive(writeTag), delay(0.2, arrive(readTag)))),
    delay(2.4, chain(
      all(readValue.opacity(1, 0.3, enterEasing), nudge(readChain.field, 1.06)),
      all(readValue.position(new Vector2(-560, readPath), 1, moveEasing), delay(0.4, readChain.flashLayer(0, palette.green, 0.3, 0.6))),
      all(readValue.position(new Vector2(-950, readPath), 0.8, moveEasing), readValue.opacity(0, 0.8, moveEasing)),
    )),
    delay(4.6, arrive(recorded)),
  );
  invalid.remove();
  range.remove();

  // Tracking and validation are layers of the chain; connectors listen to the change events.
  const featuresPosition = new Vector2(-150, 50);
  const featuresScale = 0.72;
  const connectors = labelCard('Connectors', 'pink', {x: 760, y: -60, width: 240, height: 76});
  camera.add(connectors);
  // The arrow leaves the change events band through the right walls of the outer layers.
  const start = featuresPosition.add(new Vector2(slotBox(3).right - 60, slotBox(3).top + 32).scale(featuresScale));
  const end = new Vector2(connectors.x() - 120, connectors.y());
  const listen = new Arrow({curve: {p0: {x: start.x, y: start.y}, p1: {x: start.x + 160, y: start.y}, p2: {x: end.x - 120, y: end.y}, p3: {x: end.x, y: end.y}}, color: palette.pink});
  camera.add(listen);
  yield* narrator.beat('hood-features',
    all(readChain.opacity(0, 0.6, moveEasing), writeTag.opacity(0, 0.5), readTag.opacity(0, 0.5), writeChain.position(featuresPosition, 1, moveEasing), writeChain.scale(featuresScale, 1, moveEasing)),
    delay(1, sequence(0.3, writeChain.mark(0, 'green'), writeChain.mark(1, 'cyan'), writeChain.mark(2, 'green'), writeChain.mark(3, 'green'))),
    delay(3.4, arrive(connectors)),
    delay(4, listen.grow(0.8)),
  );
  readChain.remove();
  writeTag.remove();
  readTag.remove();

  // Your own interceptor: a class with a few lines, then a new layer in the chain.
  const own = new CodeCard({fileName: 'LoggingInterceptor.cs', width: 1070, height: cardHeight(lineCount(logging), 26), codeFontSize: 26, code: logging, x: 415, y: 40, opacity: 0, scale: 0.94});
  camera.add(own);
  const next = lineOf(logging, 'next(');
  yield* narrator.beat('hood-own',
    all(connectors.opacity(0, 0.5), listen.opacity(0, 0.5)),
    delay(0.3, all(writeChain.position(new Vector2(-540, 40), 1, moveEasing), writeChain.scale(0.56, 1, moveEasing))),
    delay(1.3, cardIn(own)),
    delay(3, own.focus(next, next, 0.5)),
    delay(3.8, writeChain.addLayer(4, 'your interceptor')),
  );
  connectors.remove();
  listen.remove();

  // The morphed card hands over to one sized to the four registration lines, top-aligned so the text stays put.
  const withService = lineOf(register, 'WithService');
  const registerHeight = cardHeight(lineCount(register), 26);
  const registration = new CodeCard({fileName: 'Program.cs', width: 1070, height: registerHeight, codeFontSize: 26, code: register, x: 415, y: own.y() - own.height() / 2 + registerHeight / 2, opacity: 0});
  camera.add(registration);
  const registerDuration = narrator.duration('hood-register');
  yield* narrator.beat('hood-register',
    own.morph(register, 1.1, 'Program.cs'),
    writeChain.opacity(0, 0.8, moveEasing),
    delay(1.2, all(registration.opacity(1, 0.4), own.opacity(0, 0.4))),
    delay(1.7, registration.focus(withService, withService, 0.5)),
    delay(1.2, camera.focusOn(registration, {zoom: 1.45, duration: registerDuration - 1.4, clear: registration})),
  );
  own.remove();

  // Its log shows every write, derived values included.
  const derivedToo = new Pill({text: 'derived values too', color: 'green', size: 26, opacity: 0});
  derivedToo.offset([-1, 0]);
  camera.add(derivedToo);
  const terminal = new Terminal({transcript: useTerminal('interceptor'), title: 'Basics', width: 1080, x: 400, y: 40, opacity: 0, scale: 0.94});
  camera.add(terminal);
  derivedToo.moveToTop();
  const outputDuration = narrator.duration('hood-output');
  yield* narrator.beat('hood-output',
    camera.reset(0.8),
    all(registration.opacity(0, 0.5, moveEasing), registration.y(registration.y() - 60, 0.6, moveEasing)),
    delay(0.3, cardIn(terminal)),
    delay(0.5, terminal.run(outputDuration - 2.6)),
    delay(outputDuration - 2, all(terminal.highlight(/CoffeeMachine\.Status/, 'green'), delay(0.3, chain(
      (function* () {
        derivedToo.position(toLocal(camera, terminal.lineEnd(/CoffeeMachine\.Status/)).add([40, 0]));
      })(),
      arrive(derivedToo),
    )))),
    delay(outputDuration - 1.6, camera.focusOnPoint(new Vector2(320, 100), {zoom: 1.05, duration: 1.4, clear: terminal})),
  );
  registration.remove();

  // What else the generator writes, beside the class, which stays at a readable size.
  const small = new CodeCard({fileName: 'Boiler.cs', width: 1240, height: cardHeight(lineCount(boiler), 26), codeFontSize: 26, code: boiler, x: -170, y: 20, opacity: 0, scale: 0.8});
  camera.add(small);
  const extras = [
    new Pill({text: 'INotifyPropertyChanged', code: true, color: 'green', size: 28, opacity: 0, position: [680, -180]}),
    new Pill({text: 'property metadata', color: 'purple', size: 28, opacity: 0, position: [680, 0]}),
    new Pill({text: 'constructor (context)', color: 'blue', size: 28, opacity: 0, position: [680, 180]}),
  ];
  for (const pill of extras) {
    camera.add(pill);
  }
  yield* narrator.beat('hood-generated',
    delay(0.4, all(terminal.opacity(0, 0.6, moveEasing), leave(derivedToo, 0, -20), writeChain.opacity(0, 0.6, moveEasing), camera.reset(0.8))),
    delay(1, all(small.opacity(1, 0.6, enterEasing), small.scale(0.85, 0.8, enterEasing))),
    delay(2.6, sequence(1.4, ...extras.map(pill => arrive(pill)))),
  );
  terminal.remove();
  writeChain.remove();
  derivedToo.remove();

  const plain = new Pill({text: 'no reflection on property access', color: 'green', size: 32, opacity: 0, position: [-170, 450]});
  camera.add(plain);
  yield* narrator.beat('hood-plain',
    all(...extras.map(pill => pill.opacity(0, 0.6, moveEasing))),
    delay(0.6, arrive(plain)),
    camera.focusOnPoint(new Vector2(-170, 80), {zoom: 1.04, duration: narrator.duration('hood-plain') - 0.3, clear: small}),
  );
});
