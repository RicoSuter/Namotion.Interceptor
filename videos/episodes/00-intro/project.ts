import {episodeProject} from '../../theme/project';
import context from './scenes/context';
import hood from './scenes/hood';
import hook from './scenes/hook';
import libraries from './scenes/libraries';
import mqtt from './scenes/mqtt';
import recap from './scenes/recap';
import subject from './scenes/subject';
import tracking from './scenes/tracking';
import web from './scenes/web';

export default episodeProject([hook, libraries, subject, context, tracking, hood, mqtt, web, recap]);
