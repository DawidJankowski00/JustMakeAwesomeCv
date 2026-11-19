import { z } from 'zod';
import { emptyState, mergeState, sanitizePhoto, type CvState, type Language } from './model';

export const CURRENT_SCHEMA_VERSION = 1;

const text = z.string().max(20_000);
const listItem = z.record(z.string(), z.union([z.string().max(20_000), z.boolean()]).optional());

/**
 * Structure check for imported CVMaker files. It is deliberately loose (CVMaker files may omit fields
 * or contain extra ones) but rejects wrong types and absurd sizes; values are merged over defaults.
 */
export const cvDocumentSchema = z
  .object({
    schemaVersion: z.number().int().min(1).max(CURRENT_SCHEMA_VERSION).optional(),
    settings: z.record(z.string(), z.unknown()).optional(),
    personal: z.record(z.string(), z.union([z.string().max(3_000_000), z.null()])).optional(),
    summary: text.optional(),
    experience: z.array(listItem).max(100).optional(),
    education: z.array(listItem).max(100).optional(),
    projects: z.array(listItem).max(100).optional(),
    certifications: z.array(listItem).max(100).optional(),
    languages: z.array(listItem).max(100).optional(),
    skills: text.optional(),
    interests: text.optional(),
    extra: z.record(z.string(), z.unknown()).optional(),
    consent: text.optional(),
  })
  .loose();

export type ParseResult = { ok: true; state: CvState } | { ok: false; error: string };

/** Parses an imported JSON document (CVMaker export or a file from this app). */
export function parseCvDocument(json: string, fallbackLang: Language): ParseResult {
  let data: unknown;
  try {
    data = JSON.parse(json);
  } catch {
    return { ok: false, error: 'invalid_json' };
  }

  return parseCvData(data, fallbackLang);
}

/** Validates already parsed CV data (e.g. the content of a CV stored in the cloud). */
export function parseCvData(data: unknown, fallbackLang: Language): ParseResult {
  const parsed = cvDocumentSchema.safeParse(data);
  if (!parsed.success) {
    return { ok: false, error: 'invalid_structure' };
  }

  const state = mergeState(emptyState(fallbackLang), parsed.data);
  state.personal.photo = sanitizePhoto(state.personal.photo);
  return { ok: true, state };
}

/** The document as exported: the CVMaker schema plus the schema version. */
export function toDocument(state: CvState): CvState {
  return { ...state, schemaVersion: CURRENT_SCHEMA_VERSION };
}
