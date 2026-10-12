import {describe, expect, it} from 'vitest';
import {chapterLabel} from './headerText';

describe('chapterLabel', () => {
  it('WhenChapterTitleDiffersFromVideoTitle_ThenReturnsChapterTitle', () => {
    // Act
    const label = chapterLabel('From a class to a live system', 'The packages');

    // Assert
    expect(label).toBe('The packages');
  });

  it('WhenChapterTitleEqualsVideoTitle_ThenReturnsNothing', () => {
    // Act
    const label = chapterLabel('From a class to a live system', 'From a class to a live system');

    // Assert
    expect(label).toBe('');
  });
});
