import {describe, expect, it} from 'vitest';
import {cutAfterMatch, excludeLines, runTerminalCapture, stripAnsi} from './terminal';

describe('stripAnsi', () => {
  it('WhenTextHasColorCodes_ThenTheyAreRemoved', () => {
    // Act
    const text = stripAnsi('\u001b[32minfo\u001b[0m: started');

    // Assert
    expect(text).toBe('info: started');
  });
});

describe('runTerminalCapture', () => {
  it('WhenCommandExits_ThenReturnsPromptAndOutput', async () => {
    // Act
    const text = await runTerminalCapture({name: 'echo', command: 'node', args: ['-e', 'console.log("hello")']}, process.cwd());

    // Assert
    expect(text).toBe('$ node -e console.log("hello")\nhello\n');
  });

  it('WhenFurtherCommandsFollow_ThenEachGetsItsOwnPromptLine', async () => {
    // Act
    const text = await runTerminalCapture({
      name: 'steps',
      command: 'node',
      args: ['-e', 'console.log("one")'],
      then: [{command: 'node', args: ['-e', 'console.log("two")']}],
    }, process.cwd());

    // Assert
    expect(text).toBe('$ node -e console.log("one")\none\n$ node -e console.log("two")\ntwo\n');
  });

  it('WhenScratchIsSet_ThenCommandsRunInAnEmptyDirectoryAfterTheUncapturedSetup', async () => {
    // Act
    const text = await runTerminalCapture({
      name: 'scratch',
      command: 'node',
      args: ['-e', 'console.log(require("fs").readdirSync(".").join(","))'],
      scratch: [{command: 'node', args: ['-e', 'require("fs").writeFileSync("setup.txt", ""); console.log("hidden")']}],
    }, process.cwd());

    // Assert
    expect(text).toBe('$ node -e console.log(require("fs").readdirSync(".").join(","))\nsetup.txt\n');
  });

  it('WhenEnvIsSet_ThenCommandsSeeTheVariables', async () => {
    // Act
    const text = await runTerminalCapture({
      name: 'env',
      command: 'node',
      args: ['-e', 'console.log(process.env.CAPTURE_SETTING)'],
      env: {CAPTURE_SETTING: 'quiet'},
    }, process.cwd());

    // Assert
    expect(text).toBe('$ node -e console.log(process.env.CAPTURE_SETTING)\nquiet\n');
  });

  it('WhenUntilMatches_ThenLongRunningProcessIsStopped', async () => {
    // Arrange
    const script = 'console.log("Now listening on: http://localhost:5000"); setInterval(() => {}, 1000)';

    // Act
    const text = await runTerminalCapture({name: 'run', command: 'node', args: ['-e', script], until: 'Now listening on', timeoutSeconds: 10}, process.cwd());

    // Assert
    expect(text).toContain('Now listening on: http://localhost:5000');
  });
});

describe('excludeLines', () => {
  it('WhenLinesMatch_ThenOnlyThoseAreDropped', () => {
    // Act
    const text = excludeLines('notice: /home/user/bundle.pem\nadded package\nnotice: other\ndone\n', /^notice:/);

    // Assert
    expect(text).toBe('added package\ndone\n');
  });

  it('WhenExcludeIsSet_ThenTheTranscriptKeepsPromptsAndOtherLines', async () => {
    // Act
    const text = await runTerminalCapture({
      name: 'exclude',
      command: 'node',
      args: ['-e', 'console.log("noise"); console.log("kept")'],
      exclude: '^noise$',
    }, process.cwd());

    // Assert
    expect(text).toBe('$ node -e console.log("noise"); console.log("kept")\nkept\n');
  });
});

describe('cutAfterMatch', () => {
  it('WhenOutputContinuesAfterTheMatch_ThenLaterLinesAreDropped', () => {
    // Act
    const text = cutAfterMatch('starting\nready on 5000\nshutting down\n', /ready on \d+/);

    // Assert
    expect(text).toBe('starting\nready on 5000\n');
  });

  it('WhenNothingMatches_ThenOutputIsKept', () => {
    // Act
    const text = cutAfterMatch('starting\n', /ready/);

    // Assert
    expect(text).toBe('starting\n');
  });
});
