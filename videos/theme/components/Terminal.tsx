import {Node, Rect, Txt, type RectProps} from '@revideo/2d';
import {all, createRef, createSignal, linear, sequence, transformVectorAsPoint, tween, useThread, Vector2, waitFor, type ThreadGenerator} from '@revideo/core';
import {palette, type AccentColor} from '../palette';
import {durations, enterEasing, fonts, fontSize, moveEasing} from '../style';
import {parseTranscript, wrapLines} from '../terminalTranscript';
import {titleBarHeight, WindowFrame} from './WindowFrame';

export interface TerminalProps extends Omit<RectProps, 'height'> {
  /** Captured transcript: the prompt line followed by the output. */
  transcript: string;
  width: number;
  title?: string;
}

/** Rows of output kept on screen; older rows scroll up. The window fits its content up to this. */
const maximumRows = 12;
const padding = 36;
const lineHeight = 46;
/** Advance of one JetBrains Mono character relative to the font size. */
const characterWidth = 0.6;

/** macOS terminal window that types the captured command and streams its output. */
export class Terminal extends WindowFrame {
  private readonly scroll = createSignal(0);
  private readonly outputLines: Txt[] = [];
  private readonly marker = createRef<Rect>();
  private readonly highlighted: Txt[] = [];
  private shown = 0;
  private readonly commandText = createRef<Txt>();
  private readonly cursor = createRef<Rect>();
  private readonly command: string;
  private readonly visibleRows: number;

  public constructor(props: TerminalProps) {
    const {transcript, title, ...rest} = props;
    const parsed = parseTranscript(transcript);
    const columns = Math.floor((props.width - padding * 2) / (fontSize.terminal * characterWidth));
    const output = wrapLines(parsed.output, columns);
    const visibleRows = Math.min(output.length + 1, maximumRows);
    super({...rest, height: titleBarHeight + padding * 2 + visibleRows * lineHeight, title: title ?? 'Terminal', bodyFill: '#161618'});
    this.command = parsed.command;
    this.visibleRows = visibleRows;

    const left = -this.bodyWidth / 2 + padding;
    const top = -this.bodyHeight / 2 + padding;
    const text = {fontFamily: fonts.code, fontSize: fontSize.terminal, lineHeight};
    const time = useThread().time;
    const content = new Node({y: () => -this.scroll()});
    this.body.add(<Rect width={this.bodyWidth} height={this.bodyHeight} clip>{content}</Rect>);
    content.add(
      <Rect ref={this.marker} offset={[-1, -1]} x={left - 14} y={top} width={this.bodyWidth - padding * 2 + 28} height={lineHeight}
        radius={10} fill={palette.green} opacity={0} />,
    );
    content.add(
      <Rect layout offset={[-1, -1]} x={left} y={top} gap={14} alignItems={'center'}>
        <Txt {...text} fill={palette.green} text={'$'} />
        <Txt ref={this.commandText} {...text} fill={palette.text} text={''} />
        <Rect ref={this.cursor} width={14} height={30} radius={3} fill={palette.secondaryText}
          opacity={() => (Math.floor(time() * 2) % 2 === 0 ? 0.9 : 0)} />
      </Rect>,
    );
    output.forEach((line, index) => {
      const node = (
        <Txt {...text} offset={[-1, -1]} x={left} y={top + (index + 1) * lineHeight} fill={palette.secondaryText}
          text={line === '' ? ' ' : line} opacity={0} />
      ) as Txt;
      this.outputLines.push(node);
      content.add(node);
    });
  }

  /**
   * Types the command, then streams the output so the last line arrives within the duration. With `until`, the
   * output stops after the first line that matches it, and `stream` continues from there.
   */
  public *run(duration: number, until?: string | RegExp): ThreadGenerator {
    const typing = Math.min(1.2, duration * 0.3);
    // Set imperatively: a reactive text would create its text nodes outside the scene while drawing.
    yield* tween(typing, value => this.commandText().text(this.command.slice(0, Math.round(linear(value) * this.command.length))));
    this.cursor().remove();
    yield* this.stream(duration - typing, until);
  }

  /** Streams the next output lines, up to the first one that matches `until` or to the end, within the duration. */
  public *stream(duration: number, until?: string | RegExp): ThreadGenerator {
    const start = this.shown;
    const end = until === undefined ? this.outputLines.length : this.indexOf(until, start, this.outputLines.length) + 1;
    this.shown = end;
    const lines = this.outputLines.slice(start, end);
    const step = Math.min(0.12, Math.max(duration - 0.4, 0.2) / Math.max(lines.length, 1));
    yield* all(
      sequence(step, ...lines.map((line, offset) => {
        const overflow = start + offset + 2 - this.visibleRows;
        return all(
          line.opacity(1, durations.fast, enterEasing),
          overflow > 0 ? this.scroll(overflow * lineHeight, step * 0.9, moveEasing) : waitFor(0),
        );
      })),
      waitFor(duration),
    );
  }

  /** Brightens the latest streamed line that matches and lays a soft accent bar behind it. */
  public *highlight(match: string | RegExp, color: AccentColor = 'green', duration: number = durations.normal): ThreadGenerator {
    const line = this.outputLines[this.lastIndexOf(match, this.shown)];
    const previous = [...this.highlighted];
    this.highlighted.length = 0;
    this.highlighted.push(line);
    const marker = this.marker();
    const visible = marker.opacity() > 0;
    if (!visible) {
      marker.y(line.y());
    }
    yield* all(
      ...previous.filter(node => node !== line).map(node => node.fill(palette.secondaryText, duration, moveEasing)),
      line.fill(palette.text, duration, enterEasing),
      marker.fill(palette[color], duration, moveEasing),
      marker.opacity(0.16, duration, enterEasing),
      visible ? marker.y(line.y(), duration, moveEasing) : waitFor(0),
    );
  }

  /** World position just right of the end of the latest streamed line that matches, at its vertical center. */
  public lineEnd(match: string | RegExp): Vector2 {
    const line = this.outputLines[this.lastIndexOf(match, this.shown)];
    const local = new Vector2(line.x() + line.width(), line.y() + lineHeight / 2);
    return transformVectorAsPoint(local, line.parent()!.localToWorld());
  }

  /** Removes the highlight. */
  public *unhighlight(duration: number = durations.normal): ThreadGenerator {
    const lines = [...this.highlighted];
    this.highlighted.length = 0;
    yield* all(this.marker().opacity(0, duration, moveEasing), ...lines.map(node => node.fill(palette.secondaryText, duration, moveEasing)));
  }

  private indexOf(match: string | RegExp, from: number, to: number): number {
    for (let index = from; index < to; index++) {
      if (matches(this.outputLines[index].text(), match)) {
        return index;
      }
    }
    throw new Error(`Terminal output has no line matching ${match} after line ${from}`);
  }

  private lastIndexOf(match: string | RegExp, before: number): number {
    for (let index = before - 1; index >= 0; index--) {
      if (matches(this.outputLines[index].text(), match)) {
        return index;
      }
    }
    throw new Error(`Terminal output shows no line matching ${match} yet`);
  }
}

function matches(text: string, match: string | RegExp): boolean {
  return typeof match === 'string' ? text.includes(match) : match.test(text);
}
