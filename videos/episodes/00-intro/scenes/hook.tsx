import {makeScene2D} from '@revideo/2d';
import {all, chain, delay, sequence} from '@revideo/core';
import {Camera} from '../../../theme/components/Camera';
import {ChapterCard} from '../../../theme/components/ChapterCard';
import {FlowDiagram} from '../../../theme/components/FlowDiagram';
import {waitForFonts} from '../../../theme/fonts';
import {arrive, toLocal} from '../../../theme/motion';
import {Narrator} from '../../../theme/narrator';
import {moveEasing} from '../../../theme/style';
import {useTiming} from '../../../theme/variables';
import {architectureFlow} from '../diagrams/architecture';
import {fullStackPoints, fullStackWindows} from './fullStack';
import {pillAt, pulseBack, reverseArrow} from './helpers';

export default makeScene2D('hook', function* (view) {
  yield* waitForFonts();
  const narrator = new Narrator(view, useTiming());
  const camera = new Camera({});
  view.add(camera);

  // The finished system: a write in Swagger UI, streamed back through a GraphQL subscription.
  const windows = fullStackWindows();
  camera.add(windows);
  yield windows.left;
  yield windows.right;
  const glimpse = narrator.duration('hook-glimpse');
  yield* narrator.beat('hook-glimpse',
    windows.arrive(),
    windows.play(glimpse, {from: Math.max(windows.mark('execute-95') - 7, 0), to: windows.mark('execute-95') + 0.3}),
    delay(glimpse - 4.2, camera.focusOn(() => windows.pagePoint(windows.left, fullStackPoints.requestBody.x, fullStackPoints.requestBody.y),
      {zoom: 1.3, duration: 3.6, clear: windows.frames})),
  );

  const stream = narrator.duration('hook-stream');
  const ready = pillAt(camera, windows.pagePoint(windows.right, fullStackPoints.besideStatus.x, fullStackPoints.besideStatus.y), {text: 'Ready', color: 'green', size: 30});
  yield* narrator.beat('hook-stream',
    windows.play(stream, {from: windows.mark('execute-95') + 0.3, to: windows.mark('ready-95') + 0.6}),
    camera.focusOn(() => windows.pagePoint(windows.right, fullStackPoints.status.x, fullStackPoints.status.y + 80), {zoom: 1.25, duration: 2.4, clear: windows.frames}),
    delay(stream - 1.4, arrive(ready)),
  );

  // The windows shrink into the dashboard app of the architecture that grows around them.
  const flow = new FlowDiagram({definition: architectureFlow, scale: 0.98});
  camera.add(flow);
  yield* flow.build();
  const sync = reverseArrow(flow, 'broker', 'dashboard');
  const dashboard = toLocal(camera, flow.node('dashboard').absolutePosition());
  yield* narrator.beat('hook-problem',
    camera.reset(1.2),
    all(windows.position(dashboard, 1.1, moveEasing), windows.scale(0.13, 1.1, moveEasing), ready.opacity(0, 0.4, moveEasing)),
    delay(0.7, windows.opacity(0, 0.5, moveEasing)),
    delay(0.6, sequence(0.3, flow.reveal(0), flow.reveal(1), flow.reveal(2), all(flow.reveal(3), delay(0.2, sync.grow(0.65))), flow.reveal(4), flow.reveal(5))),
    delay(2.9, chain(
      all(flow.pulse('simulator', 'machine', 0.55), flow.pulse('dashboard', 'swagger', 0.55)),
      all(flow.pulse('machine', 'broker', 0.55), pulseBack(flow, 'broker', 'dashboard', 'green', 0.55)),
      all(flow.pulse('broker', 'dashboard', 0.55), pulseBack(flow, 'machine', 'broker', 'purple', 0.55)),
      flow.pulse('dashboard', 'graphql', 0.45),
    )),
  );
  windows.remove();
  ready.remove();

  const title = new ChapterCard({title: 'Namotion.Interceptor', kicker: 'From a class to a live system'});
  view.add(title);
  yield* narrator.beat('hook-title',
    all(flow.opacity(0.25, 0.8, moveEasing), flow.scale(0.92, 0.8, moveEasing)),
    delay(0.3, title.enter()),
  );
});
