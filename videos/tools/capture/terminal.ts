import {spawn} from 'node:child_process';
import {mkdirSync, rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import type {TerminalCapture, TerminalCommand} from './config';

export function stripAnsi(text: string): string {
  return text.replace(/\u001b\[[0-9;?]*[A-Za-z]/g, '');
}

/** Drops what a stopped process printed after the line that matched, such as its shutdown messages. */
export function cutAfterMatch(output: string, until: RegExp | null): string {
  const match = until?.exec(output);
  if (!match) {
    return output;
  }
  const lineEnd = output.indexOf('\n', match.index + match[0].length);
  return lineEnd < 0 ? output : output.slice(0, lineEnd + 1);
}

/** Removes the lines that match, keeping the rest of the output as it was. */
export function excludeLines(output: string, exclude: RegExp | null): string {
  if (!exclude) {
    return output;
  }
  return output.split('\n').filter(line => !exclude.test(line)).join('\n');
}

/**
 * Runs the command, then each command of `then`, and returns a transcript: every command's prompt line followed
 * by its combined output.
 */
export async function runTerminalCapture(capture: TerminalCapture, episodeDirectory: string): Promise<string> {
  const scratchDirectory = capture.scratch ? join(tmpdir(), capture.name) : undefined;
  if (scratchDirectory) {
    rmSync(scratchDirectory, {recursive: true, force: true});
    mkdirSync(scratchDirectory);
  }
  try {
    const directory = scratchDirectory ?? episodeDirectory;
    for (const setup of capture.scratch ?? []) {
      await runCommand(capture, setup, directory);
    }
    const exclude = capture.exclude ? new RegExp(capture.exclude) : null;
    let transcript = '';
    for (const command of [capture, ...(capture.then ?? [])]) {
      transcript += `$ ${[command.command, ...command.args].join(' ')}\n${excludeLines(await runCommand(capture, command, directory), exclude)}`;
    }
    return transcript;
  } finally {
    if (scratchDirectory) {
      rmSync(scratchDirectory, {recursive: true, force: true});
    }
  }
}

function runCommand(capture: TerminalCapture, command: TerminalCommand, directory: string): Promise<string> {
  const until = capture.until ? new RegExp(capture.until) : null;
  const timeout = (capture.timeoutSeconds ?? 120) * 1000;

  return new Promise((resolvePromise, reject) => {
    const child = spawn(command.command, command.args, {cwd: directory, env: {...process.env, NO_COLOR: '1', DOTNET_NOLOGO: '1', ...capture.env}});
    let output = '';
    let stopped = false;
    const stop = () => {
      stopped = true;
      child.kill('SIGTERM');
    };
    const timer = setTimeout(() => {
      stop();
      reject(new Error(`Terminal capture '${capture.name}' timed out after ${timeout / 1000} s`));
    }, timeout);
    const onData = (chunk: Buffer) => {
      output += chunk.toString();
      if (until && until.test(output) && !stopped) {
        stop();
      }
    };
    child.stdout.on('data', onData);
    child.stderr.on('data', onData);
    child.on('error', reject);
    child.on('close', code => {
      clearTimeout(timer);
      if (!stopped && code !== 0) {
        reject(new Error(`Terminal capture '${capture.name}' exited with ${code} in '${command.command}':\n${output}`));
        return;
      }
      resolvePromise(cutAfterMatch(stripAnsi(output), until));
    });
  });
}
