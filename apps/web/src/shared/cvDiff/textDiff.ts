export interface LineDiff {
  text: string;
  status: 'same' | 'added' | 'removed';
}

export interface WordPart {
  text: string;
  status: 'same' | 'added' | 'removed';
}

/** One changed line of a text field, with its changed words marked. */
export interface ChangedLine {
  before?: string;
  after?: string;
  parts: WordPart[];
}

/** Upper bound on DP cells (before.length * after.length) to keep LCS fast on huge texts. */
const MAX_LCS_CELLS = 250_000;

/**
 * A line-by-line comparison along the longest common subsequence, like a text diff: a line that moved
 * shows as removed in its old place and added in its new one, and repeated lines are counted.
 */
export function diffLines(before: string[], after: string[]): LineDiff[] {
  if (before.length * after.length > MAX_LCS_CELLS) {
    return [
      ...before.map((text): LineDiff => ({ text, status: 'removed' })),
      ...after.map((text): LineDiff => ({ text, status: 'added' })),
    ];
  }

  // common[i][j]: the length of the longest common subsequence of before[i..] and after[j..].
  const common = Array.from({ length: before.length + 1 }, () =>
    new Array<number>(after.length + 1).fill(0),
  );
  const at = (i: number, j: number) => common[i]?.[j] ?? 0;
  for (let i = before.length - 1; i >= 0; i--) {
    for (let j = after.length - 1; j >= 0; j--) {
      const row = common[i];
      if (row) {
        row[j] =
          before[i] === after[j] ? at(i + 1, j + 1) + 1 : Math.max(at(i + 1, j), at(i, j + 1));
      }
    }
  }

  const result: LineDiff[] = [];
  let i = 0;
  let j = 0;
  while (i < before.length || j < after.length) {
    const old = before[i];
    const now = after[j];
    if (old !== undefined && old === now) {
      result.push({ text: old, status: 'same' });
      i++;
      j++;
    } else if (old !== undefined && (now === undefined || at(i + 1, j) >= at(i, j + 1))) {
      result.push({ text: old, status: 'removed' });
      i++;
    } else if (now !== undefined) {
      result.push({ text: now, status: 'added' });
      j++;
    }
  }

  return result;
}

/**
 * Splits text into whitespace runs, words (keeping tech tokens like C#, .NET, Node.js intact), and
 * standalone punctuation so sentence-ending periods do not stick to a changed word.
 */
const TOKEN_PATTERN = /(\s+|(?:\.?[\p{L}\p{N}]+(?:[./_-][\p{L}\p{N}]+|[#+]+)*)|[^\s])/gu;

function tokenizeWords(value: string): string[] {
  return value.match(TOKEN_PATTERN) ?? [];
}

/** Merges consecutive parts with the same status for compact rendering. */
function mergeParts(parts: WordPart[]): WordPart[] {
  const merged: WordPart[] = [];
  for (const part of parts) {
    if (part.text.length === 0) {
      continue;
    }

    const previous = merged[merged.length - 1];
    if (previous?.status === part.status) {
      previous.text += part.text;
    } else {
      merged.push({ ...part });
    }
  }

  return merged;
}

/** Word-level comparison between two strings, returning merged runs of same, removed and added text. */
export function diffWords(before: string, after: string): WordPart[] {
  if (before === after) {
    return before.length === 0 ? [] : [{ text: before, status: 'same' }];
  }

  if (before.length === 0) {
    return [{ text: after, status: 'added' }];
  }

  if (after.length === 0) {
    return [{ text: before, status: 'removed' }];
  }

  const beforeTokens = tokenizeWords(before);
  const afterTokens = tokenizeWords(after);
  if (beforeTokens.length * afterTokens.length > MAX_LCS_CELLS) {
    return [
      { text: before, status: 'removed' },
      { text: after, status: 'added' },
    ];
  }

  return mergeParts(diffLines(beforeTokens, afterTokens));
}

/**
 * Compares two text values and returns only the changed lines, with changed words marked on each
 * modified line. Single-line texts produce at most one entry.
 */
export function diffText(before: string, after: string): ChangedLine[] {
  if (before === after) {
    return [];
  }

  const normalizedBefore = before.replace(/\r\n/g, '\n');
  const normalizedAfter = after.replace(/\r\n/g, '\n');
  if (normalizedBefore === normalizedAfter) {
    return [];
  }

  if (!normalizedBefore.includes('\n') && !normalizedAfter.includes('\n')) {
    return [
      {
        ...(normalizedBefore.length > 0 ? { before: normalizedBefore } : {}),
        ...(normalizedAfter.length > 0 ? { after: normalizedAfter } : {}),
        parts: diffWords(normalizedBefore, normalizedAfter),
      },
    ];
  }

  const beforeLines = normalizedBefore.length === 0 ? [] : normalizedBefore.split('\n');
  const afterLines = normalizedAfter.length === 0 ? [] : normalizedAfter.split('\n');
  const lineDiffs = diffLines(beforeLines, afterLines);

  const result: ChangedLine[] = [];
  let index = 0;
  while (index < lineDiffs.length) {
    const entry = lineDiffs[index];
    if (!entry || entry.status === 'same') {
      index++;
      continue;
    }

    // Collect one contiguous hunk of removed/added lines and pair them 1-to-1 for word-level diff.
    const removed: string[] = [];
    const added: string[] = [];
    while (index < lineDiffs.length) {
      const current = lineDiffs[index];
      if (!current || current.status === 'same') {
        break;
      }

      if (current.status === 'removed') {
        removed.push(current.text);
      } else {
        added.push(current.text);
      }

      index++;
    }

    const pairs = Math.max(removed.length, added.length);
    for (let k = 0; k < pairs; k++) {
      const oldLine = removed[k];
      const newLine = added[k];
      if (oldLine !== undefined && newLine !== undefined) {
        result.push({
          before: oldLine,
          after: newLine,
          parts: diffWords(oldLine, newLine),
        });
      } else if (oldLine !== undefined) {
        result.push({
          before: oldLine,
          parts: oldLine.length > 0 ? [{ text: oldLine, status: 'removed' }] : [],
        });
      } else if (newLine !== undefined) {
        result.push({
          after: newLine,
          parts: newLine.length > 0 ? [{ text: newLine, status: 'added' }] : [],
        });
      }
    }
  }

  return result;
}
