import type { Schemas } from '@jmac/api-client';
import { MAX_DESCRIPTION } from '@jmac/job-adapters';
import { z } from 'zod';

/**
 * Messages between the content script, the extension pages and the service worker. Only the service
 * worker talks to the API; everything it receives is checked here first. Offer data comes from the
 * page, so it is untrusted: strings are cut to the API's limits and never rendered as HTML.
 */

export type StageId = Schemas['StageId'];
export type OfferRequest = Omit<Schemas['CreateOfferRequest'], 'source' | 'id'>;

/** Limits of the API's offer validator (OfferValidators.cs). */
export const OFFER_LIMITS = {
  url: 2048,
  title: 300,
  company: 200,
  location: 200,
  description: 60_000,
  notes: 20_000,
  /** Salary amounts must be below this. */
  salary: 10_000_000,
} as const;

/** ISO 4217 code, as the API accepts it. */
export const CURRENCY = /^[A-Za-z]{3}$/;

const capped = (max: number) => z.string().transform((value) => value.slice(0, max));
const httpUrl = z
  .string()
  .max(2048)
  .refine((value) => /^https?:\/\//i.test(value) && URL.canParse(value), 'Must be an http(s) URL.');

const SOURCES = [
  'Other',
  'Manual',
  'JustJoinIt',
  'TheProtocol',
  'Olx',
  'PracaPl',
  'LinkedIn',
] as const;
const WORK_MODES = ['Remote', 'Hybrid', 'OnSite'] as const;
const PERIODS = ['Hour', 'Day', 'Month', 'Year'] as const;
export const STAGES = [
  'Saved',
  'Applied',
  'HrContact',
  'RecruitmentTask',
  'TechnicalInterview',
  'FinalStage',
  'JobOffer',
  'Rejected',
  'Withdrawn',
] as const satisfies readonly StageId[];

/** Amounts read from a page (checked against the API's limit in the form). */
const amount = z.number().nonnegative().max(1e9);
const salaryAmount = z.number().nonnegative().lt(OFFER_LIMITS.salary);

/** The offer as read from the page by an adapter (`RawOffer` of `@jmac/job-adapters`). */
export const pageOfferSchema = z.object({
  url: httpUrl,
  source: z.enum(SOURCES),
  externalId: capped(200).nullable(),
  applyUrl: httpUrl.optional().catch(undefined),
  title: capped(300).optional(),
  company: capped(200).optional(),
  location: capped(200).optional(),
  workMode: z.enum(WORK_MODES).optional(),
  salary: z
    .array(
      z.object({
        min: amount.optional(),
        max: amount.optional(),
        currency: capped(10).optional(),
        period: z.enum(PERIODS).optional(),
        gross: z.boolean().optional(),
      }),
    )
    .transform((items) => items.slice(0, 5)),
  skills: z
    .array(z.object({ name: capped(80), level: capped(40).optional() }))
    .transform((items) => items.slice(0, 60)),
  descriptionText: capped(MAX_DESCRIPTION),
  confidence: z.record(z.string(), z.number().min(0).max(1)),
});

export type PageOffer = z.output<typeof pageOfferSchema>;

/**
 * The page the user asked to save. `offer` is null when the adapter could not read the page: the form
 * then starts from the URL only.
 */
export const extractResultSchema = z.object({ url: httpUrl, offer: pageOfferSchema.nullable() });

export type ExtractResult = z.input<typeof extractResultSchema>;

const offerRequestSchema = z.object({
  url: httpUrl.nullable(),
  title: z.string().trim().min(1).max(OFFER_LIMITS.title),
  company: z.string().trim().min(1).max(OFFER_LIMITS.company),
  location: z.string().max(OFFER_LIMITS.location).nullable().default(null),
  workMode: z.enum(['Unknown', ...WORK_MODES]).default('Unknown'),
  salaryMin: salaryAmount.nullable().default(null),
  salaryMax: salaryAmount.nullable().default(null),
  salaryCurrency: z.string().regex(CURRENCY).nullable().default(null),
  salaryPeriod: z.enum(PERIODS).nullable().default(null),
  salaryIsGross: z.boolean().nullable().default(null),
  descriptionText: z.string().max(OFFER_LIMITS.description).nullable().default(null),
  applyUrl: httpUrl.nullable().default(null),
  cvLanguage: z
    .string()
    .regex(/^(pl|en)$/i)
    .nullable()
    .default(null),
  notes: z.string().max(OFFER_LIMITS.notes).nullable().default(null),
  stage: z.enum(STAGES).default('Saved'),
});

const tabId = z.number().int().nonnegative();

export const messageSchema = z.discriminatedUnion('type', [
  // From the content script on a portal page.
  z.object({ type: z.literal('status'), url: httpUrl }),
  extractResultSchema.extend({ type: z.literal('open') }),
  // From the extension's own pages (side panel, popup, options).
  z.object({ type: z.literal('draft'), tabId }),
  z.object({
    type: z.literal('save'),
    tabId: tabId.nullable(),
    idempotencyKey: z.uuid(),
    offer: offerRequestSchema,
  }),
  z.object({ type: z.literal('account') }),
  z.object({
    type: z.literal('signIn'),
    email: z.email().max(254).optional(),
    name: z.string().max(200).optional(),
    code: z.string().trim().min(1).max(32).optional(),
    port: z.number().int().min(1).max(65_535).optional(),
  }),
  z.object({ type: z.literal('signOut') }),
  z.object({ type: z.literal('queue') }),
  z.object({ type: z.literal('flush') }),
  z.object({ type: z.literal('discard'), key: z.uuid() }),
  z.object({ type: z.literal('recent') }),
  z.object({ type: z.literal('newVersion') }),
  z.object({ type: z.literal('acceptNewVersion') }),
]);

export type Message = z.input<typeof messageSchema>;
export type ParsedMessage = z.output<typeof messageSchema>;
export type MessageType = Message['type'];

/** Message types a content script may send; the rest are accepted only from extension pages. */
export const CONTENT_MESSAGES: readonly MessageType[] = ['status', 'open'];

/** Messages the service worker sends to the content script of a tab. */
export type TabMessage = { type: 'extract' } | { type: 'refresh' };

export interface SavedOffer {
  id: string;
  title: string;
  company: string;
  stage: StageId;
  appliedAt: string | null;
}

export type OfferStatus =
  | { kind: 'signedOut' }
  | { kind: 'new' }
  | { kind: 'saved'; offer: SavedOffer }
  /** The API could not be reached; saving still works (through the queue). */
  | { kind: 'unknown' };

export interface Draft {
  /** Offer URL (normalized when it could be parsed). */
  url: string;
  offer: PageOffer | null;
  capturedAt: string;
}

export interface Account {
  email: string;
  name: string;
}

export interface AccountState {
  mode: 'development' | 'local';
  /** The signed-in user, or null. */
  user: Account | null;
  /** The last user, kept after the session ended so the form can be prefilled. */
  lastEmail: string | null;
  /** True in `local` mode when the paired token was rejected (401) and needs a fresh pairing code. */
  disconnected?: boolean;
}

export type SaveResult =
  | { kind: 'saved'; offer: SavedOffer }
  | { kind: 'queued' }
  | { kind: 'duplicate'; offer: SavedOffer | null }
  | { kind: 'invalid'; errors: Record<string, string[]> }
  | { kind: 'signedOut' }
  | { kind: 'error'; code: string };

export interface QueueItem {
  key: string;
  offer: OfferRequest;
  queuedAt: string;
  attempts: number;
  /** The tab the offer was saved from; its button is updated once the offer is sent. */
  tabId?: number;
  /** Set when the API rejected the offer for good (e.g. validation); the item then waits for the user. */
  error?: string;
}

export interface QueueState {
  pending: number;
  failed: { key: string; title: string; company: string; error: string }[];
}

export interface RecentOffer extends SavedOffer {
  savedAt: string;
}

/** A new version of the extension that needs the user's consent: what it wants access to in addition. */
export interface NewVersion {
  version: string;
  access: string[];
}

export type SignInResult = { ok: true; user: Account } | { ok: false; code: string };

/** The response type of each message. */
export interface Responses {
  status: OfferStatus;
  open: { opened: boolean };
  draft: Draft | null;
  save: SaveResult;
  account: AccountState;
  signIn: SignInResult;
  signOut: AccountState;
  queue: QueueState;
  flush: QueueState;
  discard: QueueState;
  recent: RecentOffer[];
  newVersion: NewVersion | null;
  acceptNewVersion: null;
}
