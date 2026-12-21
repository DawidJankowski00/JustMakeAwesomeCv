import {
  cloneState,
  toDocument,
  type CvState,
  type Extra,
  type ListItem,
  type ListKey,
  type Personal,
  type Settings,
} from '@jmac/cv-engine';
import { diffCvVersions, type CvDiffTranslate } from '../../shared/cvDiff';

const SCALAR_TEXT_KEYS = ['summary', 'skills', 'interests', 'consent'] as const;
const LIST_KEYS: readonly ListKey[] = [
  'experience',
  'education',
  'projects',
  'certifications',
  'languages',
];

const sameValue = (a: unknown, b: unknown): boolean =>
  Object.is(a, b) || JSON.stringify(a) === JSON.stringify(b);

interface MergeScalarResult<T> {
  conflict: boolean;
  value: T;
}

function mergeScalar<T>(base: T, local: T, remote: T): MergeScalarResult<T> {
  if (sameValue(local, remote)) {
    return { conflict: false, value: remote };
  }

  if (sameValue(local, base)) {
    return { conflict: false, value: remote };
  }

  if (sameValue(remote, base)) {
    return { conflict: false, value: local };
  }

  return { conflict: true, value: local };
}

function mergeRecord<T extends Record<string, unknown>>(
  base: T,
  local: T,
  remote: T,
): { conflict: boolean; value: T } {
  const keys = new Set([...Object.keys(base), ...Object.keys(local), ...Object.keys(remote)]);
  const merged: Record<string, unknown> = {};
  let conflict = false;

  for (const key of keys) {
    const result = mergeScalar(base[key], local[key], remote[key]);
    if (result.conflict) {
      conflict = true;
    }

    if (result.value !== undefined) {
      merged[key] = result.value;
    }
  }

  return { conflict, value: merged as T };
}

function mergeSettings(
  base: Settings,
  local: Settings,
  remote: Settings,
): { conflict: boolean; value: Settings } {
  const { breaks: baseBreaks, ...baseRest } = base;
  const { breaks: localBreaks, ...localRest } = local;
  const { breaks: remoteBreaks, ...remoteRest } = remote;

  const rest = mergeRecord(
    baseRest as Record<string, unknown>,
    localRest as Record<string, unknown>,
    remoteRest as Record<string, unknown>,
  );
  const breaks = mergeRecord(
    baseBreaks as Record<string, unknown>,
    localBreaks as Record<string, unknown>,
    remoteBreaks as Record<string, unknown>,
  );

  return {
    conflict: rest.conflict || breaks.conflict,
    value: {
      ...(rest.value as Omit<Settings, 'breaks'>),
      breaks: breaks.value as Record<string, boolean>,
    },
  };
}

function norm(value: unknown): string {
  return typeof value === 'string' ? value.trim().toLowerCase() : '';
}

function primaryKey(listKey: ListKey, item: ListItem): string {
  switch (listKey) {
    case 'experience':
      return norm(item.company) || norm(item.role);
    case 'education':
      return norm(item.school) || norm(item.degree);
    case 'projects':
    case 'certifications':
    case 'languages':
      return norm(item.name);
  }
}

function fullKey(listKey: ListKey, item: ListItem): string {
  switch (listKey) {
    case 'experience':
      return `${norm(item.company)}|${norm(item.role)}`;
    case 'education':
      return `${norm(item.school)}|${norm(item.degree)}`;
    case 'certifications':
      return `${norm(item.name)}|${norm(item.issuer)}`;
    case 'projects':
    case 'languages':
      return norm(item.name);
  }
}

/**
 * True when every position `0..base.length - 1` of `side` is known to represent the same entry as
 * `base[i]` (untouched, or keeping a unique non-empty identity in `base`). Guards against merging
 * fields across entries that were moved, swapped, or replaced.
 */
function matchesBasePrefix(listKey: ListKey, base: ListItem[], side: ListItem[]): boolean {
  if (side.length < base.length) {
    return false;
  }

  const primaryCounts = new Map<string, number>();
  const fullCounts = new Map<string, number>();
  for (const item of base) {
    const p = primaryKey(listKey, item);
    if (p) {
      primaryCounts.set(p, (primaryCounts.get(p) ?? 0) + 1);
    }
    const f = fullKey(listKey, item);
    if (f) {
      fullCounts.set(f, (fullCounts.get(f) ?? 0) + 1);
    }
  }

  for (let i = 0; i < base.length; i++) {
    const baseItem = base[i];
    const sideItem = side[i];
    if (!baseItem || !sideItem) {
      return false;
    }

    if (sameValue(baseItem, sideItem)) {
      continue;
    }

    const basePrimary = primaryKey(listKey, baseItem);
    if (!basePrimary || primaryKey(listKey, sideItem) !== basePrimary) {
      return false;
    }

    if ((primaryCounts.get(basePrimary) ?? 0) > 1) {
      const baseFull = fullKey(listKey, baseItem);
      if (
        !baseFull ||
        (fullCounts.get(baseFull) ?? 0) > 1 ||
        fullKey(listKey, sideItem) !== baseFull
      ) {
        return false;
      }
    }
  }

  return true;
}

function mergeList(
  listKey: ListKey,
  base: ListItem[],
  local: ListItem[],
  remote: ListItem[],
): { conflict: boolean; value: ListItem[] } {
  if (sameValue(local, remote)) {
    return { conflict: false, value: structuredClone(remote) };
  }

  if (sameValue(local, base)) {
    return { conflict: false, value: structuredClone(remote) };
  }

  if (sameValue(remote, base)) {
    return { conflict: false, value: structuredClone(local) };
  }

  // Both sides changed the list. Merge field by field only when every base entry stayed at its
  // same position with the same identity (and at most one side appended new entries at the end).
  const localAppended = local.length > base.length;
  const remoteAppended = remote.length > base.length;
  if (
    (localAppended && remoteAppended) ||
    !matchesBasePrefix(listKey, base, local) ||
    !matchesBasePrefix(listKey, base, remote)
  ) {
    return { conflict: true, value: structuredClone(local) };
  }

  const merged: ListItem[] = [];
  let conflict = false;
  for (let i = 0; i < base.length; i++) {
    const item = mergeRecord(
      base[i] as Record<string, unknown>,
      local[i] as Record<string, unknown>,
      remote[i] as Record<string, unknown>,
    );
    if (item.conflict) {
      conflict = true;
    }

    merged.push(item.value as ListItem);
  }

  if (localAppended) {
    merged.push(...structuredClone(local.slice(base.length)));
  } else if (remoteAppended) {
    merged.push(...structuredClone(remote.slice(base.length)));
  }

  return { conflict, value: merged };
}

export type MergeCvResult = { conflict: false; cv: CvState; name: string } | { conflict: true };

/**
 * Three-way merge of a CV and its name: changes made only elsewhere are taken, the user's own
 * unsaved edits stay, and a change to the same field on both sides is reported as a conflict.
 */
export function mergeCvVersions(
  base: { cv: CvState; name: string },
  local: { cv: CvState; name: string },
  remote: { cv: CvState; name: string },
): MergeCvResult {
  const nameResult = mergeScalar(base.name, local.name, remote.name);
  if (nameResult.conflict) {
    return { conflict: true };
  }

  const merged = cloneState(local.cv);
  if (remote.cv.schemaVersion !== undefined) {
    merged.schemaVersion = remote.cv.schemaVersion;
  }

  const settings = mergeSettings(base.cv.settings, local.cv.settings, remote.cv.settings);
  if (settings.conflict) {
    return { conflict: true };
  }
  merged.settings = settings.value;

  const personal = mergeRecord(
    base.cv.personal as unknown as Record<string, unknown>,
    local.cv.personal as unknown as Record<string, unknown>,
    remote.cv.personal as unknown as Record<string, unknown>,
  );
  if (personal.conflict) {
    return { conflict: true };
  }
  merged.personal = personal.value as unknown as Personal;

  const extra = mergeRecord(
    base.cv.extra as unknown as Record<string, unknown>,
    local.cv.extra as unknown as Record<string, unknown>,
    remote.cv.extra as unknown as Record<string, unknown>,
  );
  if (extra.conflict) {
    return { conflict: true };
  }
  merged.extra = extra.value as unknown as Extra;

  for (const key of SCALAR_TEXT_KEYS) {
    const text = mergeScalar(base.cv[key], local.cv[key], remote.cv[key]);
    if (text.conflict) {
      return { conflict: true };
    }
    merged[key] = text.value;
  }

  for (const key of LIST_KEYS) {
    const list = mergeList(key, base.cv[key], local.cv[key], remote.cv[key]);
    if (list.conflict) {
      return { conflict: true };
    }
    merged[key] = list.value;
  }

  return { conflict: false, cv: merged, name: nameResult.value };
}

/** Short human-readable summary of what changed in a version saved elsewhere. */
export function describeRemoteChanges(
  before: { cv: CvState; name: string },
  after: { cv: CvState; name: string; versionNo: number },
  translate: CvDiffTranslate,
): string {
  const places: string[] = [];
  const addPlace = (label: string) => {
    if (label && !places.includes(label)) {
      places.push(label);
    }
  };

  if (before.name !== after.name) {
    addPlace(translate('cloud.name'));
  }

  for (const change of diffCvVersions(
    toDocument(before.cv) as unknown as Record<string, unknown>,
    toDocument(after.cv) as unknown as Record<string, unknown>,
    translate,
  )) {
    addPlace(change.placeLabel);
  }

  if (places.length === 0) {
    return translate('cloud.updatedVersion', { n: after.versionNo });
  }

  if (places.length <= 2) {
    return translate('cloud.updatedElsewhere', { places: places.join(', ') });
  }

  return translate('cloud.updatedElsewhereMore', {
    places: places.slice(0, 2).join(', '),
    more: places.length - 2,
  });
}
