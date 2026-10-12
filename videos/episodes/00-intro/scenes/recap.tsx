import {makeScene2D} from '@revideo/2d';
import {all, delay, sequence, Vector2} from '@revideo/core';
import {Camera} from '../../../theme/components/Camera';
import {ChapterCard} from '../../../theme/components/ChapterCard';
import {Pill} from '../../../theme/components/Pill';
import {waitForFonts} from '../../../theme/fonts';
import {arrive, leave, toLocal} from '../../../theme/motion';
import {Narrator} from '../../../theme/narrator';
import {enterEasing} from '../../../theme/style';
import {useTiming} from '../../../theme/variables';
import {connectorPackages} from '../diagrams/packages';
import {buildPackages, flash, glowBehind, labelCard, packageDiagram, revealAllPackages} from './helpers';

export default makeScene2D('recap', function* (view) {
  yield* waitForFonts();
  const narrator = new Narrator(view, useTiming());
  const camera = new Camera({});
  view.add(camera);

  const card = new ChapterCard({title: 'Recap'});
  view.add(card);
  yield* narrator.beat('recap-title', card.enter());

  const diagram = packageDiagram({y: 60, scale: 0.95});
  const {flow} = diagram;
  camera.add(flow);
  yield* buildPackages(diagram);
  yield* narrator.beat('recap-subject',
    card.exit(),
    delay(0.2, revealAllPackages(diagram)),
    delay(2, sequence(1.1, flash(flow, 'core', 'neutral'), flash(flow, 'generator', 'neutral'), flash(flow, 'tracking', 'green'))),
    delay(1.6, camera.focusOnPoint(new Vector2(0, 260), {zoom: 1.12, duration: 2.4, clear: flow.boxes})),
  );

  // Your own interceptor sits below the core, in the chain every read and write runs through.
  const yours = labelCard('your interceptor', 'orange', {width: 300, height: 64});
  camera.add(yours);
  yours.position(toLocal(camera, flow.node('core').absolutePosition()).add([0, 100]));
  const pipeline = narrator.duration('recap-pipeline');
  yield* narrator.beat('recap-pipeline',
    delay(0.4, flash(flow, 'validation', 'cyan')),
    delay(1.8, arrive(yours)),
    delay(2.8, all(flash(flow, 'core', 'neutral'), yours.scale(1.08, 0.2, enterEasing).to(1, 0.4))),
    delay(3.4, camera.focusOnPoint(new Vector2(0, 60), {zoom: 1.04, duration: pipeline - 3.6, clear: [...flow.boxes, yours]})),
  );

  yield* narrator.beat('recap-stack',
    sequence(0.9, flash(flow, 'registry', 'purple'), flash(flow, 'mqtt', 'pink'), flash(flow, 'aspnetcore', 'blue'), flash(flow, 'graphql', 'blue')),
    camera.reset(narrator.duration('recap-stack') - 0.4),
  );

  // Where to go next: the tracking episode, or the connector you need.
  const next = new Pill({text: 'next episode', color: 'green', size: 28, opacity: 0});
  camera.add(next);
  next.position(toLocal(camera, flow.node('tracking').absolutePosition()).add([380, 0]));
  const trackingGlow = glowBehind(flow, 'tracking', 'green');
  const connectorGlows = connectorPackages.map(id => glowBehind(flow, id, 'pink'));
  const closing = new ChapterCard({title: 'Namotion.Interceptor', kicker: 'From a class to a live system'});
  const recapNext = narrator.duration('recap-next');
  yield* narrator.beat('recap-next',
    leave(yours, 0, 20),
    all(trackingGlow.opacity(0.4, 0.6, enterEasing), delay(0.3, arrive(next))),
    delay(3.4, sequence(0.4, ...connectorGlows.map(glow => glow.opacity(0.4, 0.5, enterEasing)))),
    delay(recapNext - 2.6, (function* () {
      view.add(closing);
      yield* closing.enter();
    })()),
  );
});
