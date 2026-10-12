import {all, waitFor, type ThreadGenerator} from '@revideo/core';
import {minimumClipRate} from '../../../theme/clips';
import {SplitWindows} from '../../../theme/components/SplitWindows';

/**
 * Size of one page of the full-stack split recording in CSS pixels (half the capture viewport) and positions of
 * elements on those pages, read from a frame of the clip.
 */
export const fullStackPage = {width: 760, height: 800} as const;

/** CSS pixel positions on the Swagger UI page (left) and the GraphQL IDE (right), read from frames of the clip. */
export const fullStackPoints = {
  /** The endpoint list before anything is expanded. */
  endpoints: {x: 380, y: 470},
  getEndpoint: {x: 380, y: 422},
  /** The boiler temperature in the GET response, after the page scrolled to it. */
  getTemperature: {x: 230, y: 171},
  /** The expanded POST operation at the top of the page. */
  postEndpoint: {x: 380, y: 160},
  requestBody: {x: 380, y: 300},
  /** Empty space in the request body field below the typed line, for a callout. */
  belowBody: {x: 380, y: 400},
  execute: {x: 380, y: 555},
  /** The 200 response after the page scrolled to it. */
  response: {x: 220, y: 390},
  /** The 400 response body with the range message. */
  rejection: {x: 380, y: 190},
  query: {x: 250, y: 220},
  /** The status in the subscription result. */
  status: {x: 570, y: 223},
  /** Free space in the result panel below the status, for a callout. */
  besideStatus: {x: 560, y: 440},
  targetTemperature: {x: 590, y: 283},
} as const;

/**
 * Clip time at which each beat that plays the recording starts, in order, kept at least a little apart so every
 * range has some length even when two marks almost coincide.
 */
export function cutPoints(times: number[], minimumGap = 0.2): number[] {
  const cuts: number[] = [];
  for (const time of times) {
    cuts.push(cuts.length === 0 ? Math.max(time, 0) : Math.max(time, cuts[cuts.length - 1] + minimumGap));
  }
  return cuts;
}

export function fullStackWindows(props: {y?: number; scale?: number} = {}): SplitWindows {
  return new SplitWindows({
    demo: 'full-stack',
    addresses: ['localhost:5301/swagger', 'localhost:5301/graphql/'],
    pageWidth: fullStackPage.width,
    pageHeight: fullStackPage.height,
    windowWidth: 780,
    gap: 70,
    y: props.y ?? 60,
    scale: props.scale ?? 1,
  });
}

/**
 * Plays a range of the recording within a beat. A range too short for the beat plays at the slowest rate and then
 * holds its last frame, instead of running on into the range of the next beat.
 */
export function* playRange(windows: SplitWindows, duration: number, from: number, to?: number): ThreadGenerator {
  const playing = to === undefined ? duration : Math.min(duration, (to - from) / minimumClipRate);
  yield* all(windows.play(playing, {from, to}), waitFor(duration));
}
