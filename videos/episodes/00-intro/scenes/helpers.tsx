import {Circle, Node, Rect, Txt} from '@revideo/2d';
import {all, createSignal, delay, sequence, spring, Vector2, type ThreadGenerator} from '@revideo/core';
import {Arrow} from '../../../theme/components/Arrow';
import {CodeCard} from '../../../theme/components/CodeCard';
import {FlowDiagram} from '../../../theme/components/FlowDiagram';
import {Pill} from '../../../theme/components/Pill';
import {messageCurve} from '../../../theme/geometry';
import {arrive, toLocal} from '../../../theme/motion';
import {nodeColor, palette, type AccentColor, type NodeColor} from '../../../theme/palette';
import {arrivalSpring, enterEasing, fonts, moveEasing} from '../../../theme/style';
import {packageFlow, packageSteps} from '../diagrams/packages';

/** Zero-based index of the first line of the code that contains the text. */
export function lineOf(code: string, text: string, after = 0): number {
  const index = code.split('\n').findIndex((line, lineIndex) => lineIndex >= after && line.includes(text));
  if (index < 0) {
    throw new Error(`No line containing '${text}' in:\n${code}`);
  }
  return index;
}

/** Zero-based index of the last line of the code that contains the text. */
export function lastLineOf(code: string, text: string): number {
  const lines = code.split('\n');
  for (let index = lines.length - 1; index >= 0; index--) {
    if (lines[index].includes(text)) {
      return index;
    }
  }
  throw new Error(`No line containing '${text}' in:\n${code}`);
}

/** Height of a code card that shows the given number of lines without scrolling. */
export function cardHeight(lines: number, codeFontSize = 30): number {
  return 136 + lines * Math.round(codeFontSize * 1.5) + 8;
}

export function lineCount(code: string): number {
  return code.split('\n').length;
}

/** A code card that springs in: fades in while it scales up. */
export function* cardIn(card: Node, from = 0.94): ThreadGenerator {
  yield* all(card.opacity(1, 0.5, enterEasing), spring(arrivalSpring, from, 1, value => card.scale(value)));
}

/** World position just right of the given code lines, at their vertical center. */
export function besideLines(card: CodeCard, from: number, to: number, x: number): Vector2 {
  const center = card.linesCenter(from, to);
  return new Vector2(card.absolutePosition().x + x * card.absoluteScale().x, center.y);
}

/** A pill placed in `parent` at a world point, hidden until it arrives. */
export function pillAt(parent: Node, world: Vector2, props: {text: string; color?: AccentColor; code?: boolean; size?: number}, offset: [number, number] = [0, 0]): Pill {
  const pill = new Pill({...props, size: props.size ?? 26, opacity: 0});
  parent.add(pill);
  pill.position(toLocal(parent, world).add(offset));
  return pill;
}

/** A pill whose left edge sits at the world point, for callouts to the right of code lines. */
export function pillRightOf(parent: Node, world: Vector2, props: {text: string; color?: AccentColor; code?: boolean; size?: number}): Pill {
  const pill = new Pill({...props, size: props.size ?? 26, opacity: 0});
  pill.offset([-1, 0]);
  parent.add(pill);
  pill.position(toLocal(parent, world));
  return pill;
}

/** A soft glow behind a flow node, in the node's parent space, for marking or highlighting it. */
export function glowBehind(flow: FlowDiagram, id: string, color: NodeColor, grow = 26): Rect {
  const node = flow.node(id);
  const glow = new Rect({
    position: node.position(), width: node.width() + grow, height: node.height() + grow, radius: 20 + grow / 2,
    fill: nodeColor(color), opacity: 0,
  });
  flow.insert(glow, 0);
  return glow;
}

/** Adds a node to a flow diagram above its edges and below its nodes. */
export function insertBelowNodes(flow: FlowDiagram, node: Node): void {
  flow.insert(node, flow.children().indexOf(flow.boxes[0]));
}

/** An arrow over an existing edge, drawn the other way, which turns the edge into a two-way link. */
export function reverseArrow(flow: FlowDiagram, from: string, to: string, color?: string): Arrow {
  const line = flow.edge(from, to).line;
  const point = (vector: Vector2) => ({x: vector.x, y: vector.y});
  const arrow = new Arrow({curve: {p0: point(line.p3()), p1: point(line.p2()), p2: point(line.p1()), p3: point(line.p0())}, color});
  insertBelowNodes(flow, arrow);
  return arrow;
}

/** A thicker colored copy of an edge over it, for tracing a path through a diagram; `grow` draws it. */
export function overlayEdge(flow: FlowDiagram, from: string, to: string, color: NodeColor): Arrow {
  const line = flow.edge(from, to).line;
  const point = (vector: Vector2) => ({x: vector.x, y: vector.y});
  const arrow = new Arrow({curve: {p0: point(line.p0()), p1: point(line.p1()), p2: point(line.p2()), p3: point(line.p3())}, color: nodeColor(color), lineWidth: 7});
  insertBelowNodes(flow, arrow);
  return arrow;
}

/** A particle that travels an edge against its direction. */
export function* pulseBack(flow: FlowDiagram, from: string, to: string, color: NodeColor, duration = 1): ThreadGenerator {
  const line = flow.edge(from, to).line;
  const progress = createSignal(1);
  const particle = new Circle({
    size: 16, fill: nodeColor(color), opacity: 0, shadowColor: 'rgba(0, 0, 0, 0.5)', shadowBlur: 8,
    position: () => line.getPointAtPercentage(progress()).position,
  });
  flow.add(particle);
  yield* all(particle.opacity(1, 0.15), progress(0, duration, moveEasing));
  yield* particle.opacity(0, 0.2);
  particle.remove();
  yield* flow.node(from).scale(1.06, 0.18, enterEasing).to(1, 0.3, moveEasing);
}

/** Moves a node in a straight line between two points of its parent while it stays visible. */
export function* glide(node: Node, to: Vector2, duration: number): ThreadGenerator {
  yield* node.position(to, duration, moveEasing);
}

/** A soft violet area that stands for a context around the given size. */
export function contextHalo(width: number, height: number, props: {x?: number; y?: number} = {}): Rect {
  return new Rect({width, height, radius: 48, fill: palette.purple, opacity: 0, ...props});
}

/** Shows a hidden node with a short fade, for nodes that reappear rather than arrive. */
export function* fadeIn(node: Node, duration = 0.5, opacity = 1): ThreadGenerator {
  yield* node.opacity(opacity, duration, enterEasing);
}

export function* fadeOut(node: Node, duration = 0.5): ThreadGenerator {
  yield* node.opacity(0, duration, moveEasing);
}

/** A neutral rounded label, like a flow node, for a small stand-alone thing such as a device. */
export function labelCard(text: string, color: NodeColor, props: {x?: number; y?: number; width?: number; height?: number} = {}): Rect {
  const card = (
    <Rect layout direction={'row'} justifyContent={'center'} alignItems={'center'} gap={12} radius={20}
      fill={palette.card} shadowColor={'rgba(0, 0, 0, 0.45)'} shadowBlur={30} shadowOffsetY={10}
      width={props.width ?? 220} height={props.height ?? 72} x={props.x ?? 0} y={props.y ?? 0} opacity={0} scale={0.9}>
      <Circle size={12} fill={nodeColor(color)} />
      <Txt fontFamily={fonts.text} fontWeight={600} fontSize={26} fill={palette.text} text={text} />
    </Rect>
  ) as Rect;
  return card;
}

export interface PackageDiagram {
  flow: FlowDiagram;
  generatorArrow: Arrow;
}

/** The package diagram with the dashed arrow from the generator to the core. Run `build` before revealing. */
export function packageDiagram(props: {x?: number; y?: number; scale?: number} = {}): PackageDiagram {
  // The layout reaches further left (OPC UA and Dynamic) than right, so it sits a little right of center.
  const flow = new FlowDiagram({definition: packageFlow, x: props.x ?? 95, y: props.y ?? 40, scale: props.scale ?? 0.88});
  const core = packageFlow.nodes.find(node => node.id === 'core')!;
  const generator = packageFlow.nodes.find(node => node.id === 'generator')!;
  const y = core.position!.y;
  const generatorArrow = new Arrow({
    curve: messageCurve(generator.position!.x - generator.width! / 2, core.position!.x + core.width! / 2, y),
    dashed: true,
  });
  return {flow, generatorArrow};
}

/** Builds the package diagram and adds the generator arrow below its nodes. */
export function* buildPackages(diagram: PackageDiagram): ThreadGenerator {
  yield* diagram.flow.build();
  insertBelowNodes(diagram.flow, diagram.generatorArrow);
}

/** Brings the whole package diagram in at once, for chapters that return to it. */
export function* revealAllPackages(diagram: PackageDiagram): ThreadGenerator {
  const steps = [...new Set(Object.values(packageSteps))];
  yield* all(
    sequence(0.05, ...steps.map(step => diagram.flow.reveal(step))),
    delay(0.4, diagram.generatorArrow.grow(0.6)),
  );
}

/** Nudges a flow node and flashes a soft glow behind it. */
export function* flash(flow: FlowDiagram, id: string, color: NodeColor, strength = 0.35): ThreadGenerator {
  const glow = glowBehind(flow, id, color);
  yield* all(
    glow.opacity(strength, 0.25, enterEasing).to(0, 0.8, moveEasing),
    flow.node(id).scale(1.08, 0.2, enterEasing).to(1, 0.4, moveEasing),
  );
  glow.remove();
}

export {arrive};
