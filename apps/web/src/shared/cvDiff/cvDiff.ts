import i18n from '../../i18n';
import { diffText, type ChangedLine } from './textDiff';

export type ChangeKind = 'changed' | 'added' | 'removed' | 'moved';

export type CvDiffTranslate = (key: string, vars?: Record<string, string | number>) => string;

/** One field-level or entry-level difference between two CV versions. */
export interface CvChange {
  /**
   * Machine-readable path segments (e.g. ['experience', '0', 'description']). For removed list
   * entries, the index is the entry's position in `before` (so a removed and an added entry can
   * share the same path; do not use `path` alone as a UI list key or jump target for removed items).
   */
  path: string[];
  /** Human-readable translated place segments (e.g. ['Experience', 'Software House', 'Description']). */
  place: string[];
  /** Display label of the place (e.g. 'Experience, Software House, Description'). */
  placeLabel: string;
  kind: ChangeKind;
  before?: string;
  after?: string;
  /** Changed lines with word-level diff parts; empty for photo and move entries. */
  lines: ChangedLine[];
  /** 1-based original position for moved list entries. */
  movedFrom?: number;
  /** 1-based new position for moved list entries. */
  movedTo?: number;
}

type Json = Record<string, unknown>;

const defaultTranslate: CvDiffTranslate = (key, vars) => (vars ? i18n.t(key, vars) : i18n.t(key));

const isObject = (value: unknown): value is Json =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

const asText = (value: unknown): string => (typeof value === 'string' ? value.trim() : '');

const KNOWN_TOP_KEYS = [
  'personal',
  'summary',
  'experience',
  'education',
  'projects',
  'certifications',
  'languages',
  'skills',
  'interests',
  'extra',
  'consent',
  'settings',
] as const;

const PERSONAL_FIELDS = [
  'fullName',
  'title',
  'email',
  'phone',
  'location',
  'website',
  'linkedin',
  'github',
  'photo',
] as const;

const EXTRA_FIELDS = ['disability', 'disabilityDegree', 'other'] as const;

const SETTINGS_FIELDS = [
  'template',
  'accent',
  'font',
  'lang',
  'showExample',
  'fit',
  'breaks',
] as const;

interface ListSectionConfig {
  fields: readonly string[];
  keyOf: (item: Json) => string;
  labelOf: (item: Json) => string;
}

const joinLabel = (...parts: string[]) => parts.filter(Boolean).join(' — ');

const LIST_SECTIONS: Record<string, ListSectionConfig> = {
  experience: {
    fields: ['role', 'company', 'start', 'end', 'location', 'description', 'tech', 'pageBreak'],
    keyOf: (item) => `${asText(item.role)}|${asText(item.company)}`,
    labelOf: (item) => joinLabel(asText(item.role), asText(item.company)),
  },
  education: {
    fields: ['degree', 'school', 'start', 'end', 'location', 'description', 'pageBreak'],
    keyOf: (item) => `${asText(item.degree)}|${asText(item.school)}`,
    labelOf: (item) => joinLabel(asText(item.degree), asText(item.school)),
  },
  projects: {
    fields: ['name', 'link', 'description', 'tech', 'pageBreak'],
    keyOf: (item) => asText(item.name),
    labelOf: (item) => asText(item.name),
  },
  certifications: {
    fields: ['name', 'issuer', 'date', 'pageBreak'],
    keyOf: (item) => asText(item.name),
    labelOf: (item) => joinLabel(asText(item.name), asText(item.issuer)),
  },
  languages: {
    fields: ['name', 'level'],
    keyOf: (item) => asText(item.name),
    labelOf: (item) => asText(item.name),
  },
};

const KNOWN_SECTION_KEYS = new Set<string>([
  'personal',
  'summary',
  'experience',
  'education',
  'projects',
  'certifications',
  'languages',
  'skills',
  'interests',
  'extra',
  'additional',
  'consent',
  'settings',
]);

const KNOWN_FIELD_KEYS = new Set<string>([
  ...PERSONAL_FIELDS,
  ...EXTRA_FIELDS,
  ...SETTINGS_FIELDS,
  'role',
  'company',
  'start',
  'end',
  'description',
  'tech',
  'pageBreak',
  'degree',
  'school',
  'name',
  'link',
  'issuer',
  'date',
  'level',
]);

const BOOLEAN_FIELDS = new Set<string>(['disability', 'pageBreak', 'showExample']);

function sectionLabel(key: string, t: CvDiffTranslate): string {
  return KNOWN_SECTION_KEYS.has(key) ? t(`cvDiff.section.${key}`) : key;
}

function fieldLabel(key: string, t: CvDiffTranslate): string {
  return KNOWN_FIELD_KEYS.has(key) ? t(`cvDiff.field.${key}`) : key;
}

/** Canonical JSON representation with sorted object keys, used for exact equality and matching. */
function canonicalJson(value: unknown): string {
  if (value === null || typeof value !== 'object') {
    return JSON.stringify(value);
  }

  if (Array.isArray(value)) {
    return `[${value.map(canonicalJson).join(',')}]`;
  }

  const record = value as Json;
  const keys = Object.keys(value).sort();
  const pairs = keys
    .filter((key) => record[key] !== undefined)
    .map((key) => `${JSON.stringify(key)}:${canonicalJson(record[key])}`);
  return `{${pairs.join(',')}}`;
}

function formatScalar(value: unknown, t: CvDiffTranslate): string {
  if (value === undefined || value === null) {
    return '';
  }

  if (typeof value === 'boolean') {
    return t(value ? 'cvDiff.bool.true' : 'cvDiff.bool.false');
  }

  if (typeof value === 'string') {
    return value;
  }

  if (typeof value === 'number') {
    return String(value);
  }

  return canonicalJson(value);
}

function makeChange(
  path: string[],
  place: string[],
  kind: ChangeKind,
  extra: Pick<CvChange, 'before' | 'after' | 'lines' | 'movedFrom' | 'movedTo'>,
): CvChange {
  return {
    path,
    place,
    placeLabel: place.join(', '),
    kind,
    ...extra,
  };
}

function pushTextDiff(
  out: CvChange[],
  path: string[],
  place: string[],
  beforeText: string,
  afterText: string,
): void {
  const lines = diffText(beforeText, afterText);
  if (lines.length === 0) {
    return;
  }

  const kind: ChangeKind =
    beforeText.length === 0 ? 'added' : afterText.length === 0 ? 'removed' : 'changed';
  out.push(
    makeChange(path, place, kind, {
      ...(beforeText.length > 0 ? { before: beforeText } : {}),
      ...(afterText.length > 0 ? { after: afterText } : {}),
      lines,
    }),
  );
}

function diffPhoto(
  out: CvChange[],
  path: string[],
  place: string[],
  beforeValue: unknown,
  afterValue: unknown,
  t: CvDiffTranslate,
): void {
  const before = typeof beforeValue === 'string' ? beforeValue.trim() : '';
  const after = typeof afterValue === 'string' ? afterValue.trim() : '';
  if (before === after) {
    return;
  }

  if (before.length === 0) {
    out.push(makeChange(path, place, 'added', { after: t('cvDiff.photo.added'), lines: [] }));
  } else if (after.length === 0) {
    out.push(makeChange(path, place, 'removed', { before: t('cvDiff.photo.removed'), lines: [] }));
  } else {
    out.push(makeChange(path, place, 'changed', { after: t('cvDiff.photo.changed'), lines: [] }));
  }
}

function diffBooleanField(
  out: CvChange[],
  path: string[],
  place: string[],
  beforeValue: unknown,
  afterValue: unknown,
  t: CvDiffTranslate,
): void {
  const before = Boolean(beforeValue);
  const after = Boolean(afterValue);
  if (before === after) {
    return;
  }

  const beforeLabel = formatScalar(before, t);
  const afterLabel = formatScalar(after, t);
  out.push(
    makeChange(path, place, 'changed', {
      before: beforeLabel,
      after: afterLabel,
      lines: diffText(beforeLabel, afterLabel),
    }),
  );
}

function diffGenericValue(
  out: CvChange[],
  path: string[],
  place: string[],
  beforeValue: unknown,
  afterValue: unknown,
  t: CvDiffTranslate,
): void {
  if (canonicalJson(beforeValue ?? null) === canonicalJson(afterValue ?? null)) {
    return;
  }

  if (
    (isObject(beforeValue) && isObject(afterValue)) ||
    (isObject(beforeValue) && (afterValue === undefined || afterValue === null)) ||
    (isObject(afterValue) && (beforeValue === undefined || beforeValue === null))
  ) {
    const beforeObj = isObject(beforeValue) ? beforeValue : {};
    const afterObj = isObject(afterValue) ? afterValue : {};
    const keys = [...new Set([...Object.keys(beforeObj), ...Object.keys(afterObj)])].sort();
    for (const key of keys) {
      diffGenericValue(
        out,
        [...path, key],
        [...place, fieldLabel(key, t)],
        beforeObj[key],
        afterObj[key],
        t,
      );
    }

    return;
  }

  if (Array.isArray(beforeValue) || Array.isArray(afterValue)) {
    const beforeArr = Array.isArray(beforeValue) ? beforeValue : [];
    const afterArr = Array.isArray(afterValue) ? afterValue : [];
    const allObjects =
      beforeArr.every(isObject) &&
      afterArr.every(isObject) &&
      (beforeArr.length > 0 || afterArr.length > 0);
    if (allObjects) {
      diffObjectList(out, path, place, beforeArr, afterArr, undefined, t);
      return;
    }

    const beforeText = beforeArr.map((item) => formatScalar(item, t)).join('\n');
    const afterText = afterArr.map((item) => formatScalar(item, t)).join('\n');
    pushTextDiff(out, path, place, beforeText, afterText);
    return;
  }

  pushTextDiff(out, path, place, formatScalar(beforeValue, t), formatScalar(afterValue, t));
}

function orderedKeys(known: readonly string[], before: Json, after: Json): string[] {
  const knownSet = new Set(known);
  const extras = [...new Set([...Object.keys(before), ...Object.keys(after)])]
    .filter((key) => !knownSet.has(key))
    .sort();
  return [...known, ...extras];
}

function diffPersonal(out: CvChange[], before: Json, after: Json, t: CvDiffTranslate): void {
  const placeRoot = [sectionLabel('personal', t)];
  for (const key of orderedKeys(PERSONAL_FIELDS, before, after)) {
    const path = ['personal', key];
    const place = [...placeRoot, fieldLabel(key, t)];
    if (key === 'photo') {
      diffPhoto(out, path, place, before.photo, after.photo, t);
    } else {
      diffGenericValue(out, path, place, before[key], after[key], t);
    }
  }
}

function diffExtra(out: CvChange[], before: Json, after: Json, t: CvDiffTranslate): void {
  const placeRoot = [sectionLabel('extra', t)];
  for (const key of orderedKeys(EXTRA_FIELDS, before, after)) {
    const path = ['extra', key];
    const place = [...placeRoot, fieldLabel(key, t)];
    if (key === 'disability') {
      diffBooleanField(out, path, place, before.disability, after.disability, t);
    } else {
      diffGenericValue(out, path, place, before[key], after[key], t);
    }
  }
}

function diffSettings(out: CvChange[], before: Json, after: Json, t: CvDiffTranslate): void {
  const placeRoot = [sectionLabel('settings', t)];
  for (const key of orderedKeys(SETTINGS_FIELDS, before, after)) {
    const path = ['settings', key];
    const place = [...placeRoot, fieldLabel(key, t)];
    if (key === 'showExample') {
      diffBooleanField(out, path, place, before.showExample, after.showExample, t);
    } else if (key === 'fit') {
      // Missing fit defaults to 0 ("Off — natural length"), matching emptyState.
      const normalizeFit = (value: unknown) =>
        value === undefined || value === null || value === '' ? '0' : formatScalar(value, t);
      pushTextDiff(out, path, place, normalizeFit(before.fit), normalizeFit(after.fit));
    } else if (key === 'breaks') {
      const beforeBreaks = isObject(before.breaks) ? before.breaks : {};
      const afterBreaks = isObject(after.breaks) ? after.breaks : {};
      const breakKeys = [
        ...new Set([...Object.keys(beforeBreaks), ...Object.keys(afterBreaks)]),
      ].sort();
      for (const section of breakKeys) {
        diffBooleanField(
          out,
          ['settings', 'breaks', section],
          [...place, sectionLabel(section, t)],
          beforeBreaks[section],
          afterBreaks[section],
          t,
        );
      }
    } else {
      diffGenericValue(out, path, place, before[key], after[key], t);
    }
  }
}

/**
 * Longest increasing subsequence of indices: entries in the LIS kept their relative order, so only
 * matched entries outside the LIS are reported as moved.
 */
function longestIncreasingIndices(values: number[]): Set<number> {
  if (values.length <= 1) {
    return new Set(values);
  }

  const tails: number[] = [];
  const prev = new Array<number>(values.length).fill(-1);
  for (let i = 0; i < values.length; i++) {
    const value = values[i] ?? 0;
    let lo = 0;
    let hi = tails.length;
    while (lo < hi) {
      const mid = (lo + hi) >> 1;
      if ((values[tails[mid] ?? 0] ?? 0) < value) {
        lo = mid + 1;
      } else {
        hi = mid;
      }
    }

    if (lo > 0) {
      prev[i] = tails[lo - 1] ?? -1;
    }

    tails[lo] = i;
  }

  const kept = new Set<number>();
  let cursor = tails[tails.length - 1] ?? -1;
  while (cursor >= 0) {
    kept.add(values[cursor] ?? -1);
    cursor = prev[cursor] ?? -1;
  }

  return kept;
}

function genericEntryKey(item: Json): string {
  const id = asText(item.id);
  if (id) {
    return `id:${id}`;
  }

  return asText(item.name) || asText(item.title);
}

function entryIdentity(item: Json, config: ListSectionConfig | undefined): string {
  const id = asText(item.id);
  if (id) {
    return `id:${id}`;
  }

  const key = config ? config.keyOf(item) : genericEntryKey(item);
  return key.replace(/^\|+$/, '');
}

function entryLabel(
  item: Json,
  index: number,
  config: ListSectionConfig | undefined,
  t: CvDiffTranslate,
): string {
  const label = config ? config.labelOf(item) : asText(item.name) || asText(item.title);
  return label || t('cvDiff.item', { n: index + 1 });
}

function summarizeEntry(
  item: Json,
  config: ListSectionConfig | undefined,
  t: CvDiffTranslate,
): string {
  const keys = config ? orderedKeys(config.fields, item, {}) : Object.keys(item).sort();
  const lines: string[] = [];
  for (const key of keys) {
    const value = item[key];
    if (value === undefined || value === null || value === '' || value === false) {
      continue;
    }

    lines.push(`${fieldLabel(key, t)}: ${formatScalar(value, t)}`);
  }

  return lines.join('\n');
}

const WORD_PATTERN = /[\p{L}\p{N}]+(?:[./_-][\p{L}\p{N}]+|[#+]+)*/gu;

function filledFields(item: Json): [string, unknown][] {
  return Object.entries(item).filter(
    ([, value]) => value !== undefined && value !== null && value !== '' && value !== false,
  );
}

function wordsOf(value: unknown): Set<string> {
  if (typeof value !== 'string') {
    return new Set();
  }

  return new Set((value.toLowerCase().match(WORD_PATTERN) ?? []).filter((w) => w.length > 0));
}

function pairSimilarity(
  a: Json,
  b: Json,
): { exactShared: number; wordOverlap: number; minFilled: number } {
  const filledA = new Map(filledFields(a));
  const filledB = new Map(filledFields(b));
  let exactShared = 0;
  let wordOverlap = 0;

  for (const [key, valA] of filledA) {
    if (!filledB.has(key)) {
      continue;
    }

    const valB = filledB.get(key);
    if (canonicalJson(valA) === canonicalJson(valB)) {
      exactShared++;
    } else {
      const wordsA = wordsOf(valA);
      const wordsB = wordsOf(valB);
      for (const word of wordsA) {
        if (wordsB.has(word)) {
          wordOverlap++;
        }
      }
    }
  }

  return { exactShared, wordOverlap, minFilled: Math.min(filledA.size, filledB.size) };
}

function isSoleInGap(
  beforeIndex: number,
  afterIndex: number,
  beforeLength: number,
  afterLength: number,
  matched: Map<number, number>,
  usedBefore: Set<number>,
): boolean {
  let prevAfter = -1;
  let nextAfter = afterLength;
  let prevBefore = -1;
  let nextBefore = beforeLength;

  for (const [aIdx, bIdx] of matched) {
    if (aIdx < afterIndex && aIdx > prevAfter) {
      prevAfter = aIdx;
      prevBefore = bIdx;
    } else if (aIdx > afterIndex && aIdx < nextAfter) {
      nextAfter = aIdx;
      nextBefore = bIdx;
    }
  }

  if (beforeIndex <= prevBefore || beforeIndex >= nextBefore) {
    return false;
  }

  let unmatchedBeforeInGap = 0;
  for (let b = prevBefore + 1; b < nextBefore; b++) {
    if (!usedBefore.has(b)) {
      unmatchedBeforeInGap++;
    }
  }

  let unmatchedAfterInGap = 0;
  for (let a = prevAfter + 1; a < nextAfter; a++) {
    if (!matched.has(a)) {
      unmatchedAfterInGap++;
    }
  }

  return unmatchedBeforeInGap === 1 && unmatchedAfterInGap === 1;
}

function matchEntries(
  before: Json[],
  after: Json[],
  config: ListSectionConfig | undefined,
): Map<number, number> {
  // Maps afterIndex -> beforeIndex.
  const matched = new Map<number, number>();
  const usedBefore = new Set<number>();

  // Pass 1: exact canonical equality (handles repeated identical entries cleanly first).
  const byExact = new Map<string, number[]>();
  before.forEach((item, index) => {
    const sig = canonicalJson(item);
    byExact.set(sig, [...(byExact.get(sig) ?? []), index]);
  });
  after.forEach((item, afterIndex) => {
    const queue = byExact.get(canonicalJson(item));
    const beforeIndex = queue?.shift();
    if (beforeIndex !== undefined) {
      matched.set(afterIndex, beforeIndex);
      usedBefore.add(beforeIndex);
    }
  });

  // Pass 2: primary identity key (1-to-1 in order).
  const byKey = new Map<string, number[]>();
  before.forEach((item, index) => {
    if (usedBefore.has(index)) {
      return;
    }

    const key = entryIdentity(item, config);
    if (key) {
      byKey.set(key, [...(byKey.get(key) ?? []), index]);
    }
  });
  after.forEach((item, afterIndex) => {
    if (matched.has(afterIndex)) {
      return;
    }

    const key = entryIdentity(item, config);
    const beforeIndex = key ? byKey.get(key)?.shift() : undefined;
    if (beforeIndex !== undefined) {
      matched.set(afterIndex, beforeIndex);
      usedBefore.add(beforeIndex);
    }
  });

  // Pass 3: similarity / same-slot fallback for renamed entries (e.g. company/role/project/cert renamed).
  // Completely replaced entries (nothing in common) stay removed + added.
  const candidates: { afterIndex: number; beforeIndex: number; score: number }[] = [];
  for (let afterIndex = 0; afterIndex < after.length; afterIndex++) {
    if (matched.has(afterIndex)) {
      continue;
    }

    const afterItem = after[afterIndex];
    if (!afterItem) {
      continue;
    }

    for (let beforeIndex = 0; beforeIndex < before.length; beforeIndex++) {
      if (usedBefore.has(beforeIndex)) {
        continue;
      }

      const beforeItem = before[beforeIndex];
      if (!beforeItem) {
        continue;
      }

      const { exactShared, wordOverlap, minFilled } = pairSimilarity(beforeItem, afterItem);
      const soleInGap = isSoleInGap(
        beforeIndex,
        afterIndex,
        before.length,
        after.length,
        matched,
        usedBefore,
      );
      const nameless = !entryIdentity(beforeItem, config) && !entryIdentity(afterItem, config);
      const strongFieldMatch =
        exactShared >= 1 && (exactShared >= 2 || (minFilled > 0 && exactShared * 2 >= minFilled));
      const sameSlotEdit = soleInGap && (exactShared >= 1 || wordOverlap >= 1 || nameless);

      if (strongFieldMatch || sameSlotEdit) {
        const score = exactShared * 100 + wordOverlap * 10 + (soleInGap ? 1 : 0);
        candidates.push({ afterIndex, beforeIndex, score });
      }
    }
  }

  candidates.sort((a, b) => b.score - a.score);
  for (const candidate of candidates) {
    if (!matched.has(candidate.afterIndex) && !usedBefore.has(candidate.beforeIndex)) {
      matched.set(candidate.afterIndex, candidate.beforeIndex);
      usedBefore.add(candidate.beforeIndex);
    }
  }

  return matched;
}

function diffObjectList(
  out: CvChange[],
  path: string[],
  place: string[],
  before: Json[],
  after: Json[],
  config: ListSectionConfig | undefined,
  t: CvDiffTranslate,
): void {
  const matched = matchEntries(before, after, config);
  const usedBefore = new Set(matched.values());

  const matchedBeforeInAfterOrder: number[] = [];
  for (let afterIndex = 0; afterIndex < after.length; afterIndex++) {
    const beforeIndex = matched.get(afterIndex);
    if (beforeIndex !== undefined) {
      matchedBeforeInAfterOrder.push(beforeIndex);
    }
  }

  const stationary = longestIncreasingIndices(matchedBeforeInAfterOrder);

  // Walk after entries in order: report added entries, moved entries, and field edits on matched entries.
  after.forEach((afterItem, afterIndex) => {
    const beforeIndex = matched.get(afterIndex);
    const label = entryLabel(afterItem, afterIndex, config, t);
    const entryPath = [...path, String(afterIndex)];
    const entryPlace = [...place, label];

    if (beforeIndex === undefined) {
      const summary = summarizeEntry(afterItem, config, t);
      out.push(
        makeChange(entryPath, entryPlace, 'added', {
          ...(summary.length > 0 ? { after: summary } : {}),
          lines: summary.length > 0 ? diffText('', summary) : [],
        }),
      );
      return;
    }

    if (!stationary.has(beforeIndex)) {
      const movedFrom = beforeIndex + 1;
      const movedTo = afterIndex + 1;
      out.push(
        makeChange(entryPath, entryPlace, 'moved', {
          before: t('cvDiff.position', { n: movedFrom }),
          after: t('cvDiff.position', { n: movedTo }),
          lines: [],
          movedFrom,
          movedTo,
        }),
      );
    }

    const beforeItem = before[beforeIndex] ?? {};
    const fields = config
      ? orderedKeys(config.fields, beforeItem, afterItem)
      : orderedKeys([], beforeItem, afterItem);
    for (const field of fields) {
      const fieldPath = [...entryPath, field];
      const fieldPlace = [...entryPlace, fieldLabel(field, t)];
      if (BOOLEAN_FIELDS.has(field)) {
        diffBooleanField(out, fieldPath, fieldPlace, beforeItem[field], afterItem[field], t);
      } else {
        diffGenericValue(out, fieldPath, fieldPlace, beforeItem[field], afterItem[field], t);
      }
    }
  });

  // Report removed entries in their original order.
  before.forEach((beforeItem, beforeIndex) => {
    if (usedBefore.has(beforeIndex)) {
      return;
    }

    const label = entryLabel(beforeItem, beforeIndex, config, t);
    const summary = summarizeEntry(beforeItem, config, t);
    out.push(
      makeChange([...path, String(beforeIndex)], [...place, label], 'removed', {
        ...(summary.length > 0 ? { before: summary } : {}),
        lines: summary.length > 0 ? diffText(summary, '') : [],
      }),
    );
  });
}

function asObjectList(value: unknown): Json[] {
  return Array.isArray(value) ? value.filter(isObject) : [];
}

/**
 * Pure function that lists every difference between two CV contents as place, before and after,
 * with changed words marked. Covers every section of the CVMaker schema, personal details,
 * settings, and unknown fields; photo changes never include raw image data.
 */
export function diffCvVersions(
  before: Json | null | undefined,
  after: Json | null | undefined,
  t: CvDiffTranslate = defaultTranslate,
): CvChange[] {
  const left = before ?? {};
  const right = after ?? {};
  const changes: CvChange[] = [];

  for (const key of KNOWN_TOP_KEYS) {
    if (key === 'personal') {
      diffPersonal(
        changes,
        isObject(left.personal) ? left.personal : {},
        isObject(right.personal) ? right.personal : {},
        t,
      );
    } else if (key === 'extra') {
      diffExtra(
        changes,
        isObject(left.extra) ? left.extra : {},
        isObject(right.extra) ? right.extra : {},
        t,
      );
    } else if (key === 'settings') {
      diffSettings(
        changes,
        isObject(left.settings) ? left.settings : {},
        isObject(right.settings) ? right.settings : {},
        t,
      );
    } else if (key in LIST_SECTIONS) {
      diffObjectList(
        changes,
        [key],
        [sectionLabel(key, t)],
        asObjectList(left[key]),
        asObjectList(right[key]),
        LIST_SECTIONS[key],
        t,
      );
    } else {
      diffGenericValue(changes, [key], [sectionLabel(key, t)], left[key], right[key], t);
    }
  }

  // Unknown top-level fields (and schemaVersion if it actually differs).
  const knownSet = new Set<string>(KNOWN_TOP_KEYS);
  const extraKeys = [...new Set([...Object.keys(left), ...Object.keys(right)])]
    .filter((key) => !knownSet.has(key))
    .sort();
  for (const key of extraKeys) {
    diffGenericValue(changes, [key], [sectionLabel(key, t)], left[key], right[key], t);
  }

  return changes;
}
