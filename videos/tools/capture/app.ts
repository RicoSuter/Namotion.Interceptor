import {spawn, spawnSync, type ChildProcess} from 'node:child_process';
import {resolve} from 'node:path';
import type {AppConfig} from './config';

export interface RunningApp {
  baseUrl: string;
  stop(): void;
}

/**
 * Builds the apps before the first one starts, so `startApp` can skip the build: each app then starts in about a
 * second, and an app does not run for long before the ones after it are up, for example a simulator that should
 * still be cold when a demo records it.
 */
export function buildApps(apps: AppConfig[], episodeDirectory: string): void {
  for (const app of apps) {
    const result = spawnSync('dotnet', ['build', resolve(episodeDirectory, app.project), '-nologo', '-verbosity:quiet'], {stdio: 'inherit'});
    if (result.status !== 0) {
      throw new Error(`Building ${app.project} failed with code ${result.status}`);
    }
  }
}

/** Starts an app that `buildApps` built and waits until it answers its ready path. */
export async function startApp(app: AppConfig, episodeDirectory: string): Promise<RunningApp> {
  const baseUrl = `http://localhost:${app.port}`;
  const child: ChildProcess = spawn(
    'dotnet',
    ['run', '--no-build', '--project', resolve(episodeDirectory, app.project), '--urls', baseUrl],
    // Own process group so stop() also ends the app process that dotnet run starts.
    {detached: true, stdio: ['ignore', 'inherit', 'inherit']},
  );
  const stop = () => {
    if (child.pid !== undefined && child.exitCode === null) {
      process.kill(-child.pid, 'SIGTERM');
    }
  };

  const deadline = Date.now() + 180_000;
  while (Date.now() < deadline) {
    if (child.exitCode !== null) {
      throw new Error(`App exited with code ${child.exitCode} before it was ready`);
    }
    try {
      const response = await fetch(`${baseUrl}${app.readyPath}`);
      if (response.ok) {
        return {baseUrl, stop};
      }
    } catch {
      // Not listening yet.
    }
    await new Promise(resolveDelay => setTimeout(resolveDelay, 500));
  }
  stop();
  throw new Error(`App did not answer ${baseUrl}${app.readyPath} within 180 s`);
}
