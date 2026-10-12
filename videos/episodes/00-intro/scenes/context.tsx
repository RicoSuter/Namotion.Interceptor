import {makeScene2D, Node} from '@revideo/2d';
import {all, chain, delay, sequence, Vector2} from '@revideo/core';
import programSource from '../sample/Basics/Program.cs?raw';
import {Camera} from '../../../theme/components/Camera';
import {ChapterCard} from '../../../theme/components/ChapterCard';
import {CodeCard} from '../../../theme/components/CodeCard';
import {FlowDiagram} from '../../../theme/components/FlowDiagram';
import {Pill} from '../../../theme/components/Pill';
import {waitForFonts} from '../../../theme/fonts';
import {arrive, leave, nudge, toLocal} from '../../../theme/motion';
import {Narrator} from '../../../theme/narrator';
import {extractRegion} from '../../../theme/regions';
import {enterEasing, moveEasing} from '../../../theme/style';
import {useTiming} from '../../../theme/variables';
import {fullMachineFlow, machineChildren, plainMachineFlow} from '../diagrams/machine';
import {cardHeight, cardIn, contextHalo, flash, glowBehind, lineCount, lineOf} from './helpers';

const contextCode = extractRegion(programSource, 'Context');
const createMachine = extractRegion(programSource, 'CreateMachine');
const replaceWaterTank = extractRegion(programSource, 'ReplaceWaterTank');

/** A one-node diagram that stands in for a replaced child, in the tree's space at the child's position. */
function replacement(tree: FlowDiagram, id: string): FlowDiagram {
  const definition = fullMachineFlow.nodes.find(node => node.id === id)!;
  const node = new FlowDiagram({definition: {nodes: [{...definition, step: 0}], edges: []}, position: tree.node(id).position()});
  tree.add(node);
  return node;
}

export default makeScene2D('context', function* (view) {
  yield* waitForFonts();
  const narrator = new Narrator(view, useTiming());
  const camera = new Camera({});
  view.add(camera);

  const card = new ChapterCard({title: 'The context'});
  view.add(card);
  yield* narrator.beat('context-title', card.enter());

  // The tree first appears plain, then a context gives it behavior and color.
  const group = new Node({scale: 0.85});
  camera.add(group);
  const plain = new FlowDiagram({definition: plainMachineFlow});
  const tree = new FlowDiagram({definition: fullMachineFlow, opacity: 0});
  group.add(plain);
  group.add(tree);
  yield* plain.build();
  yield* tree.build();
  const halo = contextHalo(1480, 470);
  group.insert(halo, 0);
  const haloLabel = new Pill({text: 'context', color: 'purple', size: 30, opacity: 0, y: -235});
  group.add(haloLabel);
  const why = narrator.duration('context-why');
  yield* narrator.beat('context-why',
    card.exit(),
    delay(0.3, plain.reveal(0)),
    delay(2.6, all(halo.opacity(0.16, 1.2, enterEasing), delay(0.4, arrive(haloLabel)))),
    tree.reveal(0),
    delay(4.4, all(tree.opacity(1, 1.4, moveEasing), plain.opacity(0, 1.4, moveEasing))),
    camera.focusOnPoint(new Vector2(0, 0), {zoom: 1.06, duration: why - 0.3}),
  );
  plain.remove();

  // The tree moves down to make room for the code above it.
  const code = new CodeCard({fileName: 'Program.cs', width: 1000, height: cardHeight(lineCount(createMachine)), y: -190, opacity: 0, scale: 0.94});
  camera.add(code);
  const fullTracking = lineOf(contextCode, 'WithFullPropertyTracking');
  yield* narrator.beat('context-create',
    camera.reset(1),
    all(group.y(230, 1.1, moveEasing), group.scale(0.8, 1.1, moveEasing)),
    delay(0.6, cardIn(code)),
    delay(0.8, code.show(contextCode, 1.6)),
    delay(4.4, code.focus(fullTracking, fullTracking, 0.6)),
  );

  // The bundle opens into three features under the card, then folds back into its line.
  const lineEnd = toLocal(camera, code.linesCenter(fullTracking)).add([180, 0]);
  const features = ['equality check', 'derived properties', 'change events'].map(text => {
    const pill = new Pill({text, color: 'green', size: 26, opacity: 0, scale: 0.6, position: lineEnd});
    camera.add(pill);
    return pill;
  });
  // To the right of the card, one above the other.
  const fanned = [new Vector2(720, -300), new Vector2(720, -200), new Vector2(720, -100)];
  const fullTrackingDuration = narrator.duration('context-full-tracking');
  yield* narrator.beat('context-full-tracking',
    sequence(1.2, ...features.map((pill, index) => all(
      pill.opacity(1, 0.4, enterEasing), pill.scale(1, 0.6, enterEasing), pill.position(fanned[index], 0.8, moveEasing),
    ))),
    delay(fullTrackingDuration - 1.2, all(...features.map(pill => all(pill.position(lineEnd, 0.8, moveEasing), pill.scale(0.6, 0.8, moveEasing), pill.opacity(0, 0.8, moveEasing))))),
    delay(fullTrackingDuration - 0.6, nudge(code, 1.02)),
  );
  for (const pill of features) {
    pill.remove();
  }

  // The context flows from the root down every edge to the children.
  const glows = new Map(['machine', ...machineChildren].map(id => [id, glowBehind(tree, id, 'purple', 30)]));
  const machineLine = lineOf(createMachine, 'new CoffeeMachine');
  yield* narrator.beat('context-root',
    code.morph(createMachine, 1.2),
    delay(1.4, code.focus(machineLine, machineLine, 0.5)),
    delay(1.6, all(halo.opacity(0, 1, moveEasing), leave(haloLabel, 0, -20), glows.get('machine')!.opacity(0.3, 1, enterEasing))),
    delay(3.4, all(...machineChildren.map((id, index) => delay(index * 0.15, chain(
      tree.pulse('machine', id, 0.9),
      glows.get(id)!.opacity(0.3, 0.5, enterEasing),
    ))))),
  );
  halo.remove();
  haloLabel.remove();

  // Replacing the water tank detaches the old one and attaches the new one.
  const newTank = replacement(tree, 'tank');
  yield* newTank.build();
  const newTankGlow = glowBehind(tree, 'tank', 'purple', 30);
  const oldTank = tree.node('tank');
  const oldTankGlow = glows.get('tank')!;
  const slide = 170;
  // Badges on the nodes' lower edges, in the tree's space, so they move with the nodes.
  const detached = new Pill({text: 'detached', color: 'pink', size: 30, opacity: 0, position: oldTank.position().add([0, slide + 52])});
  const attached = new Pill({text: 'attached', color: 'green', size: 30, opacity: 0, position: oldTank.position().add([0, 52])});
  tree.add(detached);
  tree.add(attached);
  yield* narrator.beat('context-lifecycle',
    code.morph(replaceWaterTank, 1),
    camera.focusOnPoint(new Vector2(0, 40), {zoom: 1.03, duration: narrator.duration('context-lifecycle') - 0.2, clear: code}),
    delay(1.6, all(oldTank.y(oldTank.y() + slide, 1, moveEasing), oldTank.opacity(0.35, 1, moveEasing), oldTankGlow.opacity(0, 0.6, moveEasing))),
    delay(2.4, arrive(detached)),
    delay(3.6, newTank.reveal(0)),
    delay(4.2, arrive(attached)),
    delay(5, newTankGlow.opacity(0.3, 0.8, enterEasing)),
  );

  // Collections are assigned as a whole: an edit inside bounces off, a new one replaces the node.
  const recipes = tree.node('recipes');
  const recipesPosition = toLocal(camera, recipes.absolutePosition());
  const newRecipes = replacement(tree, 'recipes');
  yield* newRecipes.build();
  const newRecipesGlow = glowBehind(tree, 'recipes', 'purple', 30);
  const editInside = new Pill({text: 'edit inside', color: 'pink', size: 26, opacity: 0, position: recipesPosition.add([-60, -150])});
  const assign = new Pill({text: 'assign a new one', color: 'green', size: 26, opacity: 0, position: recipesPosition.add([0, -150])});
  camera.add(editInside);
  camera.add(assign);
  yield* narrator.beat('context-collections',
    all(detached.opacity(0, 0.6, moveEasing), attached.opacity(0, 0.6, moveEasing), oldTank.opacity(0, 0.6, moveEasing), code.opacity(0, 0.8, moveEasing)),
    camera.focusOnPoint(recipesPosition.add([-300, -100]), {zoom: 1.15, duration: 1.6}),
    delay(1, flash(tree, 'recipes', 'green')),
    delay(2, chain(
      arrive(editInside),
      editInside.position(recipesPosition.add([-20, -70]), 0.35, moveEasing),
      all(editInside.position(recipesPosition.add([-200, -180]), 0.6, enterEasing), editInside.opacity(0, 0.8, moveEasing)),
    )),
    delay(4.8, arrive(assign)),
    delay(5.8, all(
      recipes.y(recipes.y() + 160, 1, moveEasing), recipes.opacity(0, 1, moveEasing), glows.get('recipes')!.opacity(0, 0.6, moveEasing),
      delay(0.5, newRecipes.reveal(0)),
      delay(1, newRecipesGlow.opacity(0.3, 0.6, enterEasing)),
    )),
  );
});
