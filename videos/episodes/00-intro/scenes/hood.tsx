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
  return {left: -560 + slot * 90, right: 560 - slot * 90, top: -280 + slot * 60, bottom: 250 - slot * 26};
}

const fieldBox = {left: -120, right: 120, top: 30, bottom: 136};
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

  public constructor(labels: Array<string | null>, value: string, props: {x?: number; y?: number; scale?: number; slot?: (index: number) => ReturnType<typeof slotBox>; field?: typeof fieldBox}) {
    super({x: props.x ?? 0, y: props.y ?? 0, scale: props.scale ?? 1});
    const box = props.slot ?? slotBox;
    labels.forEach((text, index) => {
      const slot = box(index);
      const width = slot.right - slot.left;
      const height = slot.bottom - slot.top;
      const center = new Vector2((slot.left + slot.right) / 2, (slot.top + slot.bottom) / 2);
      const rect = new Rect({position: center, width, height, radius: 36, fill: layerFills[index], opacity: text === null ? 0 : 1, shadowColor: 'rgba(0, 0, 0, 0.35)', shadowBlur: 24, shadowOffsetY: 6});
      const flash = new Rect({position: center, width, height, radius: 36, fill: palette.secondaryText, opacity: 0});
      const dot = new Circle({x: slot.left + 34, y: slot.top + 32, size: 14, fill: palette.secondaryText, opacity: text === null ? 0 : 1});
      const label = new Txt({x: slot.left + 54, y: slot.top + 32, offset: [-1, 0], text: text ?? '', fontFamily: fonts.text, fontWeight: 600, fontSize: 36, fill: palette.text, opacity: text === null ? 0 : 1});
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
    this.field.add(new Txt({text: 'field', fontFamily: fonts.text, fontWeight: 500, fontSize: 24, fill: palette.secondaryText}));
    this.value = new Txt({text: value, fontFamily: fonts.code, fontWeight: 600, fontSize: 36, fill: palette.text});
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
  const code = new CodeCard({fileName: 'Boiler.cs', width: 1240, height: cardHeight(lineCount(boiler), 26), codeFontSize: 26, code: boiler, y: 60, opacity: 0, scale: 0.94});
  camera.add(code);
  const target = lineOf(boiler, 'double TargetTemperature');
  const line = new Pill({text: boiler.split('\n')[target].trim(), code: true, size: 28, opacity: 0});
  camera.add(line);
  const getter = new Pill({text: 'getter', color: 'blue', size: 32, opacity: 0, position: [-260, -330]});
  const setter = new Pill({text: 'setter', color: 'pink', size: 32, opacity: 0, position: [260, -330]});
  camera.add(getter);
  camera.add(setter);
  yield* narrator.beat('hood-expand',
    card.exit(),
    delay(0.2, cardIn(code)),
    delay(1, code.focus(target, target, 0.6)),
    delay(1.6, chain(
      (function* () {
        line.position(toLocal(camera, code.linesCenter(target)).add([-90, 0]));
      })(),
      all(line.opacity(1, 0.4, enterEasing), line.position(new Vector2(0, -330), 1.2, moveEasing), code.opacity(0.35, 1, moveEasing)),
    )),
    delay(4.4, all(line.opacity(0, 0.5, moveEasing), line.scale(0.8, 0.5, moveEasing))),
    delay(4.5, all(arrive(getter), arrive(setter))),
  );
  line.remove();

  // The setter opens into the write chain: nested interceptors around the field.
  const writeChain = new LayerChain(['equality check', 'validation', 'derived properties', 'change events', null], '93', {y: 30});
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
  const changing = new Pill({text: 'OnTargetTemperatureChanging', code: true, color: 'orange', size: 26, opacity: 0, position: [-560, -350]});
  camera.add(changing);
  const value = new Pill({text: '95', code: true, color: 'pink', size: 30, opacity: 0});
  writeChain.add(value);
  value.position(new Vector2(-860, pathY));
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
    camera.focusOnPoint(new Vector2(0, 40), {zoom: 1.06, duration: narrator.duration('hood-chain') - 0.3}),
  );
  changing.remove();

  // After the chain: the changed hook and the event that UI bindings listen to.
  const changed = new Pill({text: 'OnTargetTemperatureChanged', code: true, color: 'orange', size: 26, opacity: 0, position: [560, -350]});
  const propertyChanged = new Pill({text: 'PropertyChanged', code: true, color: 'green', size: 26, opacity: 0, position: [560, 0]});
  const ui = labelCard('UI', 'green', {x: 780, y: 330, width: 160, height: 72});
  camera.add(changed);
  camera.add(propertyChanged);
  camera.add(ui);
  yield* narrator.beat('hood-after',
    camera.reset(0.8),
    all(ride(value, 900, 0.9), value.opacity(0, 0.9, moveEasing)),
    delay(0.6, arrive(changed)),
    delay(2.6, all(arrive(ui), arrive(propertyChanged))),
    delay(3.4, propertyChanged.position(new Vector2(700, 250), 1.2, moveEasing)),
    delay(4.6, nudge(ui, 1.1)),
  );

  // Writing the same value again stops at the equality check.
  const again = new Pill({text: '95', code: true, color: 'pink', size: 30, opacity: 0, position: [-860, pathY]});
  writeChain.add(again);
  yield* narrator.beat('hood-equality',
    all(leave(changed, 0, -20), leave(propertyChanged, 0, -20), leave(ui, 0, 20)),
    delay(0.4, all(again.opacity(1, 0.3, enterEasing), ride(again, writeChain.wall(0) + 50, 1.2))),
    delay(2.2, chain(ride(again, writeChain.wall(1) - 40, 0.6), all(writeChain.flashLayer(0, palette.secondaryText, 0.4), nudge(again, 1.15)))),
    camera.focusOnPoint(new Vector2(-150, 40), {zoom: 1.08, duration: 3}),
    delay(6, again.opacity(0, 0.6, moveEasing)),
  );
  changed.remove();
  propertyChanged.remove();
  ui.remove();
  again.remove();

  // Validation stops an out-of-range value before the field changes.
  const invalid = new Pill({text: '120', code: true, color: 'pink', size: 30, opacity: 0, position: [-860, pathY]});
  writeChain.add(invalid);
  const range = new Pill({text: '85 to 96 °C', color: 'pink', size: 28, opacity: 0, position: [slotBox(1).left + 60, slotBox(0).bottom + 50]});
  writeChain.add(range);
  yield* narrator.beat('hood-validation',
    camera.focusOnPoint(new Vector2(-200, 40), {zoom: 1.08, duration: 1.6}),
    delay(1.6, chain(
      all(invalid.opacity(1, 0.3, enterEasing), ride(invalid, writeChain.wall(1) + 50, 1.4)),
      ride(invalid, writeChain.wall(2) - 40, 0.5),
      all(writeChain.flashLayer(1, palette.pink, 0.4), nudge(invalid, 1.15), delay(0.3, arrive(range))),
    )),
    delay(5.4, nudge(writeChain.field, 1.08)),
  );

  // Reads have their own chain below; the derived properties layer records them.
  const readChain = new LayerChain(['derived properties'], '95', {
    y: 290, scale: 0.85,
    slot: () => ({left: -450, right: 450, top: -120, bottom: 120}),
    field: {left: -120, right: 120, top: -40, bottom: 80},
  });
  readChain.opacity(0);
  camera.add(readChain);
  const readValue = new Pill({text: '95', code: true, color: 'green', size: 30, opacity: 0, position: [0, 20]});
  readChain.add(readValue);
  const recorded = new Pill({text: 'recorded', color: 'green', size: 26, opacity: 0, position: [260, -84]});
  readChain.add(recorded);
  yield* narrator.beat('hood-reads',
    camera.reset(1),
    all(invalid.opacity(0, 0.5), leave(range, 0, -20)),
    delay(0.3, all(writeChain.scale(0.7, 1.1, moveEasing), writeChain.y(-200, 1.1, moveEasing))),
    delay(1, all(readChain.opacity(1, 0.6, enterEasing), readChain.y(260, 0.8, moveEasing))),
    delay(2.6, all(readValue.opacity(1, 0.3, enterEasing), readValue.position(new Vector2(-600, 20), 1.6, moveEasing), delay(1.2, readValue.opacity(0, 0.4)))),
    delay(4.4, arrive(recorded)),
    delay(5, readChain.flashLayer(0, palette.green, 0.3)),
  );
  invalid.remove();
  range.remove();

  // Tracking and validation are layers of the chain; connectors listen to the change events.
  const featuresPosition = new Vector2(-150, 30);
  const featuresScale = 0.78;
  const connectors = labelCard('Connectors', 'pink', {x: 760, y: -60, width: 240, height: 76});
  camera.add(connectors);
  // The arrow leaves the change events band through the right walls of the outer layers.
  const start = featuresPosition.add(new Vector2(slotBox(3).right - 60, slotBox(3).top + 32).scale(featuresScale));
  const end = new Vector2(connectors.x() - 120, connectors.y());
  const listen = new Arrow({curve: {p0: {x: start.x, y: start.y}, p1: {x: start.x + 160, y: start.y}, p2: {x: end.x - 120, y: end.y}, p3: {x: end.x, y: end.y}}, color: palette.pink});
  camera.add(listen);
  yield* narrator.beat('hood-features',
    all(readChain.opacity(0, 0.6, moveEasing), writeChain.position(featuresPosition, 1, moveEasing), writeChain.scale(featuresScale, 1, moveEasing)),
    delay(1, sequence(0.3, writeChain.mark(0, 'green'), writeChain.mark(1, 'cyan'), writeChain.mark(2, 'green'), writeChain.mark(3, 'green'))),
    delay(3.4, arrive(connectors)),
    delay(4, listen.grow(0.8)),
  );
  readChain.remove();

  // Your own interceptor: a class with a few lines, then a new layer in the chain.
  const own = new CodeCard({fileName: 'LoggingInterceptor.cs', width: 1080, height: cardHeight(lineCount(logging), 26), codeFontSize: 26, code: logging, x: 400, y: 40, opacity: 0, scale: 0.94});
  camera.add(own);
  const next = lineOf(logging, 'next(');
  yield* narrator.beat('hood-own',
    all(connectors.opacity(0, 0.5), listen.opacity(0, 0.5)),
    delay(0.3, all(writeChain.position(new Vector2(-560, 40), 1, moveEasing), writeChain.scale(0.62, 1, moveEasing))),
    delay(1.3, cardIn(own)),
    delay(3, own.focus(next, next, 0.5)),
    delay(3.8, writeChain.addLayer(4, 'your interceptor')),
  );
  connectors.remove();
  listen.remove();

  const withService = lineOf(register, 'WithService');
  yield* narrator.beat('hood-register',
    own.morph(register, 1.1, 'Program.cs'),
    delay(1.2, own.focus(withService, withService, 0.5)),
    writeChain.opacity(0, 0.8, moveEasing),
    camera.focusOnPoint(new Vector2(400, 0), {zoom: 1.1, duration: 2.4, clear: own}),
  );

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
    all(own.opacity(0, 0.5, moveEasing), own.y(-40, 0.6, moveEasing)),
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
  own.remove();

  // What else the generator writes, around the class.
  const small = new CodeCard({fileName: 'Boiler.cs', width: 1240, height: cardHeight(lineCount(boiler), 26), codeFontSize: 26, code: boiler, y: 40, opacity: 0, scale: 0.6});
  camera.add(small);
  const extras = [
    new Pill({text: 'INotifyPropertyChanged', code: true, color: 'green', size: 28, opacity: 0, position: [-560, -300]}),
    new Pill({text: 'property metadata', color: 'purple', size: 28, opacity: 0, position: [600, -60]}),
    new Pill({text: 'constructor (context)', color: 'blue', size: 28, opacity: 0, position: [-560, 380]}),
  ];
  for (const pill of extras) {
    camera.add(pill);
  }
  yield* narrator.beat('hood-generated',
    delay(0.4, all(terminal.opacity(0, 0.6, moveEasing), leave(derivedToo, 0, -20), writeChain.opacity(0, 0.6, moveEasing), camera.reset(0.8))),
    delay(1, all(small.opacity(1, 0.6, enterEasing), small.scale(0.68, 0.8, enterEasing))),
    delay(2.6, sequence(1.4, ...extras.map(pill => arrive(pill)))),
  );
  terminal.remove();
  writeChain.remove();
  derivedToo.remove();

  const plain = new Pill({text: 'no reflection on property access', color: 'green', size: 30, opacity: 0, position: [0, 400]});
  camera.add(plain);
  yield* narrator.beat('hood-plain',
    all(...extras.map(pill => pill.opacity(0, 0.6, moveEasing))),
    delay(0.6, arrive(plain)),
    camera.focusOnPoint(new Vector2(0, 100), {zoom: 1.05, duration: narrator.duration('hood-plain') - 0.3}),
  );
});
