import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { TFunction } from 'i18next';
import { api, ApiError, unwrap, type Schemas } from '../../shared/api';
import { fetchProfile, invalidateProfile, updateEntry, type EntryTypes, type Profile } from './api';
import { experienceSpec, projectSpec, type EntrySpec, type EntryValues } from './values';

export type TranslateText = Schemas['TranslateText'];
export type TranslatedText = Schemas['TranslatedText'];

/** The API's limits of one request (more texts are sent in several). */
export const MAX_TEXTS = 40;
export const MAX_TOTAL = 20_000;

/** The text fields of an entry kept in both languages (besides the bullets and elements). */
const PAIRS: Record<string, string> = {
  descriptionPl: 'descriptionEn',
  descriptionEn: 'descriptionPl',
};

/**
 * A text that has one language only. Its key says where it is: `f:<field>` for a field (the one with
 * text), `i:<row key>:pl|en` for a bullet or an element (the language it has).
 */
export interface MissingText {
  key: string;
  from: 'pl' | 'en';
  text: string;
}

/** Every text of the form with one language filled and the other empty. */
export function missingTexts(value: EntryValues): MissingText[] {
  const missing: MissingText[] = [];
  for (const [name, other] of Object.entries(PAIRS)) {
    const text = value.fields[name]?.trim() ?? '';
    if (name in value.fields && text !== '' && !value.fields[other]?.trim()) {
      missing.push({ key: `f:${name}`, from: name.endsWith('Pl') ? 'pl' : 'en', text });
    }
  }

  for (const row of value.items) {
    const pl = row.textPl.trim();
    const en = row.textEn.trim();
    if (pl && !en) {
      missing.push({ key: `i:${row.key}:pl`, from: 'pl', text: pl });
    } else if (en && !pl) {
      missing.push({ key: `i:${row.key}:en`, from: 'en', text: en });
    }
  }

  return missing;
}

/** The form's element ID part of the field a proposal goes into: a field name or `items.<n>.pl|en`. */
export function targetOf(value: EntryValues, key: string): string | null {
  const [type, ...rest] = key.split(':');
  if (type === 'f') {
    return PAIRS[rest[0] ?? ''] ?? null;
  }

  const from = rest.pop();
  const index = value.items.findIndex((row) => row.key === rest.join(':'));
  return index < 0 ? null : `items.${String(index)}.${from === 'pl' ? 'en' : 'pl'}`;
}

/** Puts a proposal into the empty field it is for; a field filled meanwhile stays as it is. */
export function applyProposal(value: EntryValues, key: string, text: string): EntryValues {
  const [type, ...rest] = key.split(':');
  if (type === 'f') {
    const target = PAIRS[rest[0] ?? ''];
    return target && !value.fields[target]?.trim()
      ? { ...value, fields: { ...value.fields, [target]: text } }
      : value;
  }

  const from = rest.pop();
  const rowKey = rest.join(':');
  return {
    ...value,
    items: value.items.map((row) => {
      if (row.key !== rowKey) {
        return row;
      }

      if (from === 'pl') {
        return row.textEn.trim() ? row : { ...row, textEn: text };
      }

      return row.textPl.trim() ? row : { ...row, textPl: text };
    }),
  };
}

/** Why a proposal was not given, for the user. */
export function notProposed(t: TFunction, result: TranslatedText): string {
  const facts = [...result.missing, ...result.added];
  return facts.length > 0
    ? t('profile.translate.changed', { facts: facts.join(', ') })
    : t('profile.translate.none');
}

/** The message of a failed request: without AI, what to set up. */
export function translateError(aiError: (error: unknown) => string, t: TFunction, error: unknown) {
  return error instanceof ApiError && error.code === 'ai_not_configured'
    ? t('profile.translate.setup')
    : aiError(error);
}

/** Groups texts into requests within the API's limits. */
export function batches<T extends { text: string }>(texts: T[]): T[][] {
  const all: T[][] = [];
  let current: T[] = [];
  let length = 0;
  for (const text of texts) {
    if (
      current.length > 0 &&
      (current.length >= MAX_TEXTS || length + text.text.length > MAX_TOTAL)
    ) {
      all.push(current);
      current = [];
      length = 0;
    }

    current.push(text);
    length += text.text.length;
  }

  if (current.length > 0) {
    all.push(current);
  }

  return all;
}

const translate = async (texts: MissingText[]) => {
  const results: TranslatedText[] = [];
  for (const batch of batches(texts)) {
    const answer = await unwrap(api.POST('/api/v1/ai/translate', { body: { texts: batch } }));
    results.push(...answer.texts);
  }

  return results;
};

/** Proposals for the given texts; nothing is saved. */
export function useTranslate() {
  return useMutation({ mutationFn: translate });
}

/** The kinds of entries with texts in both languages. */
type BilingualKind = 'experiences' | 'projects';

/** A text of the library missing a language: its entry, where it is in it and the text. */
export interface LibraryText extends MissingText {
  kind: BilingualKind;
  entryId: string;
  /** The key within the entry's form (`f:…` or `i:…`). */
  formKey: string;
  heading: string;
  /** Which text of the entry: a field's label key, or a bullet / element number. */
  place: { label: string; n?: number };
}

/** Every text of the library that has one language only, entry by entry. */
export function libraryMissingTexts(profile: Profile): LibraryText[] {
  const texts: LibraryText[] = [];
  const add = (kind: BilingualKind, entryId: string, heading: string, value: EntryValues) => {
    for (const text of missingTexts(value)) {
      const [type] = text.key.split(':');
      const row = value.items.findIndex((item) => text.key.startsWith(`i:${item.key}:`));
      texts.push({
        ...text,
        key: `${kind}|${entryId}|${text.key}`,
        kind,
        entryId,
        formKey: text.key,
        heading,
        place:
          type === 'f'
            ? { label: `profile.field.${text.key.slice(2)}` }
            : { label: kind === 'projects' ? 'profile.element' : 'profile.bullet', n: row + 1 },
      });
    }
  };

  for (const entry of profile.experiences) {
    add('experiences', entry.id, experienceSpec.heading(entry), experienceSpec.toValues(entry));
  }

  for (const entry of profile.projects) {
    add('projects', entry.id, projectSpec.heading(entry), projectSpec.toValues(entry));
  }

  return texts;
}

/** An approved proposal: the text it is for and the translation as the user left it. */
export interface ChosenTranslation {
  text: LibraryText;
  translation: string;
}

async function saveKind<K extends BilingualKind>(
  kind: K,
  spec: EntrySpec<K>,
  entries: EntryTypes[K]['entry'][],
  chosen: ChosenTranslation[],
) {
  let saved = 0;
  for (const entry of entries) {
    const changes = chosen.filter((c) => c.text.kind === kind && c.text.entryId === entry.id);
    if (changes.length === 0) {
      continue;
    }

    const before = spec.toValues(entry);
    const after = changes.reduce(
      (value, c) => applyProposal(value, c.text.formKey, c.translation),
      before,
    );
    const body = spec.toRequest(after, entry.sortOrder, entry);
    if (JSON.stringify(body) !== JSON.stringify(spec.toRequest(before, entry.sortOrder, entry))) {
      await updateEntry(kind, entry.id, body);
      saved++;
    }
  }

  return saved;
}

/**
 * Saves the proposals the user approved. Each entry is read again first and only its still empty fields
 * are filled, so a change made meanwhile (another tab, the desktop app) is never overwritten.
 */
export function useSaveTranslations() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: async (chosen: ChosenTranslation[]) => {
      const profile = await fetchProfile(client);
      return (
        (await saveKind('experiences', experienceSpec, profile.experiences, chosen)) +
        (await saveKind('projects', projectSpec, profile.projects, chosen))
      );
    },
    onSettled: () => invalidateProfile(client),
  });
}
