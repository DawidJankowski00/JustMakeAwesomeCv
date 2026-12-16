import type { Schemas } from '@jmac/api-client';
import { http, HttpResponse, type JsonBodyType } from 'msw';

type OfferDetails = Schemas['OfferDetails'];
type StageId = Schemas['StageId'];
type FileResponse = Schemas['FileResponse'];
type TimelineEntry = Schemas['TimelineEntry'];

const problem = (status: number, code: string) =>
  HttpResponse.json(
    { status, title: code, code },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  );

export const STAGES: Schemas['StageResponse'][] = (
  [
    ['Saved', 'Zapisana', 'Saved', '#64748b', false, false],
    ['Applied', 'Złożona', 'Applied', '#2563eb', false, false],
    ['HrContact', 'Kontakt HR', 'HR contact', '#0891b2', true, false],
    ['RecruitmentTask', 'Zadanie rekrutacyjne', 'Recruitment task', '#7c3aed', true, false],
    ['TechnicalInterview', 'Rozmowa techniczna', 'Technical interview', '#c026d3', true, false],
    ['FinalStage', 'Etap końcowy', 'Final stage', '#d97706', true, false],
    ['JobOffer', 'Oferta pracy', 'Job offer', '#16a34a', true, false],
    ['Rejected', 'Odrzucona', 'Rejected', '#dc2626', false, true],
    ['Withdrawn', 'Rezygnacja', 'Withdrawn', '#78716c', false, true],
  ] as const
).map(([id, labelPl, labelEn, color, isActivePipeline, isTerminal], index) => ({
  id,
  code: id.toLowerCase(),
  labelPl,
  labelEn,
  icon: '',
  color,
  sortPriority: index * 10,
  isActivePipeline,
  isTerminal,
}));

const ACTIVE = new Set(STAGES.filter((s) => s.isActivePipeline).map((s) => s.id));

interface Stored {
  offer: OfferDetails;
  rowVersion: number;
  timeline: TimelineEntry[];
}

/**
 * In-memory fake of the offer, file and statistics endpoints (paths, ETags, If-Match, duplicate
 * detection by URL, Problem Details codes), for screen tests with MSW. Blob uploads go to a fake
 * storage host, like the signed URLs of the real API.
 */
export class FakeOffersApi {
  readonly offers = new Map<string, Stored>();
  readonly files = new Map<string, FileResponse>();
  /** Files whose bytes reached the fake storage. */
  private readonly stored = new Set<string>();
  readonly requests: { method: string; url: URL; headers: Headers; body: unknown }[] = [];
  readonly reminders: Schemas['ReminderResponse'][] = [];
  /** Stage changes fail with this status when set (to test rollbacks). */
  failStageChanges: number | null = null;
  /** The AI extraction's answer, or a Problem Details failure (status and extra fields). */
  extraction:
    | Schemas['OfferExtractionResponse']
    | { status: number; problem: Record<string, unknown> & { code: string } }
    | null = null;
  /** When set, the extraction answers only after this promise settles (to type while it runs). */
  extractionHold: Promise<void> | null = null;
  /** The CV tailoring answer, or a Problem Details failure (status and extra fields). */
  tailoring:
    | Schemas['TailoringResponse']
    | { status: number; problem: Record<string, unknown> & { code: string } }
    | null = null;
  /** The CV drafts Claude prepared, with the tailored CV each one makes. */
  readonly drafts = new Map<
    string,
    { summary: Schemas['TailoringDraftSummary']; tailoring: Schemas['TailoringResponse'] }
  >();
  /** The saved CVs, by ID, that an offer can go with. */
  readonly cvNames = new Map<string, string>();
  /** Making the PDF of a CV fails with this code (503) when set. */
  failCvPdf: string | null = null;
  /** Stage changes of these offers fail with the given status. */
  readonly failStageFor = new Map<string, number>();
  private nextId = 1;
  private clock = Date.parse('2026-11-01T10:00:00Z');

  private now() {
    this.clock += 60_000;
    return new Date(this.clock).toISOString();
  }

  private id(prefix: string) {
    return `${prefix}-${String(this.nextId++)}`;
  }

  seed(fields: Partial<OfferDetails> & { title: string; company: string }): OfferDetails {
    const now = this.now();
    const id = this.id('offer');
    const stage = fields.stage ?? 'Applied';
    const offer: OfferDetails = {
      id,
      source: 'Manual',
      sourceUrl: null,
      normalizedUrl: null,
      sourceExternalId: null,
      applyUrl: null,
      location: null,
      workMode: 'Unknown',
      contractTypes: null,
      seniority: null,
      salaryMin: null,
      salaryMax: null,
      salaryCurrency: null,
      salaryPeriod: null,
      salaryIsGross: null,
      descriptionText: null,
      descriptionMarkdown: null,
      appliedAt: stage === 'Saved' ? null : now,
      cvLanguage: null,
      sentCvVersionId: null,
      sentCvLabel: null,
      expiresAt: null,
      notes: null,
      rating: null,
      createdAt: now,
      updatedAt: now,
      folders: ['CV', 'Recruitment tasks', 'Correspondence', 'Notes', 'Other'].map((name, i) => ({
        id: `${id}-folder-${String(i)}`,
        parentId: null,
        name,
        kind:
          (['Cv', 'RecruitmentTask', 'Correspondence', 'Notes', 'Other'] as const)[i] ?? 'Other',
        sortOrder: i,
      })),
      ...fields,
      stage,
    };
    this.offers.set(id, {
      offer,
      rowVersion: 1,
      timeline: [
        {
          id: this.id('history'),
          fromStage: null,
          toStage: stage,
          changedAt: now,
          note: null,
          source: 'Web',
        },
      ],
    });
    return offer;
  }

  remind(offerId: string, text: string, dueAt: string) {
    this.reminders.push({
      id: this.id('reminder'),
      offerId,
      text,
      dueAt,
      doneAt: null,
      source: 'Desktop',
      createdAt: this.now(),
    });
  }

  etag(id: string) {
    const stored = this.offers.get(id);
    return stored ? `"${stored.rowVersion.toString(16).padStart(16, '0')}"` : '';
  }

  /** Simulates an edit from another device. */
  changeElsewhere(id: string, patch: Partial<OfferDetails>) {
    const stored = this.offers.get(id);
    if (stored) {
      Object.assign(stored.offer, patch, { updatedAt: this.now() });
      stored.rowVersion++;
    }
  }

  private summary({ offer }: Stored): Schemas['OfferSummary'] {
    const { id, title, company, location, workMode, source, sourceUrl, stage, appliedAt } = offer;
    return {
      id,
      title,
      company,
      location,
      workMode,
      source,
      sourceUrl,
      stage,
      appliedAt,
      salaryMin: offer.salaryMin,
      salaryMax: offer.salaryMax,
      salaryCurrency: offer.salaryCurrency,
      salaryPeriod: offer.salaryPeriod,
      rating: offer.rating,
      cvLanguage: offer.cvLanguage,
      createdAt: offer.createdAt,
      updatedAt: offer.updatedAt,
    };
  }

  private async record(request: Request) {
    const body: unknown = ['GET', 'DELETE'].includes(request.method)
      ? undefined
      : await request
          .clone()
          .json()
          .catch(() => undefined);
    this.requests.push({
      method: request.method,
      url: new URL(request.url),
      headers: request.headers,
      body,
    });
    return body;
  }

  private json(body: JsonBodyType, id?: string, status = 200) {
    return HttpResponse.json(body, { status, headers: id ? { ETag: this.etag(id) } : {} });
  }

  private attachCv(offer: OfferDetails, cvId: string, versionNo: number): boolean {
    const name = this.cvNames.get(cvId);
    if (name === undefined) return false;
    offer.sentCvVersionId = `${cvId}-v${String(versionNo)}`;
    offer.sentCvLabel = `${name} v${String(versionNo)}`;
    return true;
  }

  private changeStage(stored: Stored, stage: StageId, note: string | null) {
    const changedAt = this.now();
    stored.timeline.push({
      id: this.id('history'),
      fromStage: stored.offer.stage,
      toStage: stage,
      changedAt,
      note,
      source: 'Web',
    });
    stored.offer.stage = stage;
    stored.offer.updatedAt = changedAt;
    stored.offer.appliedAt ??= stage === 'Saved' ? null : changedAt;
    stored.rowVersion++;
  }

  handlers() {
    return [
      http.get('*/api/v1/stages', () => HttpResponse.json(STAGES)),

      http.get('*/api/v1/offers', async ({ request }) => {
        await this.record(request);
        const query = new URL(request.url).searchParams;
        const q = query.get('q')?.toLowerCase();
        let list = [...this.offers.values()];
        if (query.get('stage')) list = list.filter((s) => s.offer.stage === query.get('stage'));
        if (query.get('inProgress') === 'true')
          list = list.filter((s) => ACTIVE.has(s.offer.stage));
        if (query.get('source')) list = list.filter((s) => s.offer.source === query.get('source'));
        if (query.get('workMode'))
          list = list.filter((s) => s.offer.workMode === query.get('workMode'));
        if (q) {
          list = list.filter((s) =>
            [s.offer.title, s.offer.company, s.offer.notes ?? ''].some((v) =>
              v.toLowerCase().includes(q),
            ),
          );
        }

        // Like the API: descending by default, ascending with dir=asc.
        const sort = query.get('sort') ?? 'updated';
        const key = (s: Stored) =>
          sort === 'company'
            ? s.offer.company.toLowerCase()
            : sort === 'title'
              ? s.offer.title.toLowerCase()
              : sort === 'applied'
                ? (s.offer.appliedAt ?? '')
                : sort === 'stage'
                  ? String(STAGES.findIndex((stage) => stage.id === s.offer.stage)).padStart(2, '0')
                  : s.offer.updatedAt;
        const direction = query.get('dir') === 'asc' ? 1 : -1;
        list.sort((a, b) => key(a).localeCompare(key(b)) * direction);
        const offset = Number(query.get('cursor') ?? 0);
        const limit = Number(query.get('limit') ?? 50);
        const page = list.slice(offset, offset + limit);
        return HttpResponse.json({
          items: page.map((s) => this.summary(s)),
          nextCursor: offset + limit < list.length ? String(offset + limit) : null,
        });
      }),

      http.get('*/api/v1/offers/duplicates', async ({ request }) => {
        await this.record(request);
        const query = new URL(request.url).searchParams;
        const url = query.get('url');
        const company = query.get('company')?.toLowerCase();
        const title = query.get('title')?.toLowerCase();
        const all = [...this.offers.values()];
        const exact = url ? all.find((s) => s.offer.sourceUrl === url) : undefined;
        const similar = all
          .filter(
            (s) =>
              s !== exact &&
              company &&
              title &&
              s.offer.company.toLowerCase() === company &&
              s.offer.title.toLowerCase().includes(title.split(' ')[0] ?? ''),
          )
          .map((s) => ({ offer: this.summary(s), titleSimilarity: 0.8 }));
        return HttpResponse.json({ exact: exact ? this.summary(exact) : null, similar });
      }),

      http.post('*/api/v1/offers', async ({ request }) => {
        const body = (await this.record(request)) as Partial<OfferDetails> & {
          url: string | null;
          title: string;
          company: string;
          cvId: string | null;
          cvVersionNo: number | null;
        };
        if (body.url && [...this.offers.values()].some((s) => s.offer.sourceUrl === body.url)) {
          return problem(409, 'offer_duplicate');
        }

        const { url, cvId, cvVersionNo, ...fields } = body;
        if (cvId && !this.cvNames.has(cvId)) return problem(400, 'cv_version_invalid');
        const offer = this.seed({ ...fields, sourceUrl: url, source: url ? 'Other' : 'Manual' });
        if (cvId) this.attachCv(offer, cvId, cvVersionNo ?? 1);
        return this.json(offer, offer.id, 201);
      }),

      http.get('*/api/v1/offers/cv-uses', async ({ request }) => {
        await this.record(request);
        const uses: Schemas['OfferCvUse'][] = [];
        for (const { offer } of this.offers.values()) {
          const match = /^(.+)-v(\d+)$/.exec(offer.sentCvVersionId ?? '');
          if (match) {
            uses.push({
              offerId: offer.id,
              title: offer.title,
              company: offer.company,
              cvId: match[1] ?? '',
              versionNo: Number(match[2]),
            });
          }
        }

        return HttpResponse.json(uses);
      }),

      http.get('*/api/v1/offers/:id', async ({ request, params }) => {
        await this.record(request);
        const stored = this.offers.get(String(params.id));
        return stored ? this.json(stored.offer, stored.offer.id) : problem(404, 'offer_not_found');
      }),

      http.put('*/api/v1/offers/:id', async ({ request, params }) => {
        const body = (await this.record(request)) as Partial<OfferDetails> & { url: string | null };
        const stored = this.offers.get(String(params.id));
        if (!stored) return problem(404, 'offer_not_found');
        const ifMatch = request.headers.get('If-Match');
        if (ifMatch && ifMatch !== this.etag(stored.offer.id))
          return problem(412, 'precondition_failed');
        const { url, ...fields } = body;
        Object.assign(stored.offer, fields, { sourceUrl: url, updatedAt: this.now() });
        stored.rowVersion++;
        return this.json(stored.offer, stored.offer.id);
      }),

      http.put('*/api/v1/offers/:id/cv', async ({ request, params }) => {
        const body = (await this.record(request)) as Schemas['SetOfferCvRequest'];
        const stored = this.offers.get(String(params.id));
        if (!stored) return problem(404, 'offer_not_found');
        const ifMatch = request.headers.get('If-Match');
        if (ifMatch && ifMatch !== this.etag(stored.offer.id))
          return problem(412, 'precondition_failed');
        if (body.cvId === null) {
          stored.offer.sentCvVersionId = null;
          stored.offer.sentCvLabel = null;
        } else if (!this.attachCv(stored.offer, body.cvId, body.versionNo ?? 1)) {
          return problem(400, 'cv_version_invalid');
        }

        stored.rowVersion++;
        return this.json(stored.offer, stored.offer.id);
      }),

      http.post('*/api/v1/offers/:id/cv/pdf', async ({ request, params }) => {
        await this.record(request);
        const stored = this.offers.get(String(params.id));
        if (!stored) return problem(404, 'offer_not_found');
        if (this.failCvPdf) return problem(503, this.failCvPdf);
        if (!stored.offer.sentCvLabel) return problem(409, 'offer_without_cv');
        const id = this.id('file');
        const file: FileResponse = {
          id,
          offerId: stored.offer.id,
          folderId: stored.offer.folders[0]?.id ?? '',
          fileName: `${stored.offer.sentCvLabel}.pdf`,
          contentType: 'application/pdf',
          sizeBytes: 1234,
          sha256: id,
          status: 'Available',
          uploadedAt: this.now(),
          uploadedFrom: 'Api',
        };
        this.files.set(id, file);
        this.stored.add(id);
        return HttpResponse.json(file);
      }),

      http.delete('*/api/v1/offers/:id', async ({ request, params }) => {
        await this.record(request);
        return this.offers.delete(String(params.id))
          ? new HttpResponse(null, { status: 204 })
          : problem(404, 'offer_not_found');
      }),

      http.post('*/api/v1/offers/:id/stage', async ({ request, params }) => {
        const body = (await this.record(request)) as { stage: StageId; note: string | null };
        const failure = this.failStageChanges ?? this.failStageFor.get(String(params.id));
        if (failure) return problem(failure, 'unexpected');
        const stored = this.offers.get(String(params.id));
        if (!stored) return problem(404, 'offer_not_found');
        this.changeStage(stored, body.stage, body.note);
        return this.json(stored.offer, stored.offer.id);
      }),

      http.get('*/api/v1/offers/:id/timeline', async ({ request, params }) => {
        await this.record(request);
        const stored = this.offers.get(String(params.id));
        return stored ? HttpResponse.json(stored.timeline) : problem(404, 'offer_not_found');
      }),

      http.get('*/api/v1/offers/:id/reminders', async ({ request, params }) => {
        await this.record(request);
        return HttpResponse.json(this.reminders.filter((r) => r.offerId === params.id));
      }),

      http.post('*/api/v1/reminders/:id/done', async ({ request, params }) => {
        await this.record(request);
        const reminder = this.reminders.find((r) => r.id === params.id);
        if (!reminder) return problem(404, 'reminder_not_found');
        reminder.doneAt = this.now();
        return HttpResponse.json(reminder);
      }),

      http.get('*/api/v1/offers/:offerId/files', async ({ request, params }) => {
        await this.record(request);
        return HttpResponse.json(
          [...this.files.values()].filter(
            (f) => f.offerId === params.offerId && this.stored.has(f.id),
          ),
        );
      }),

      http.post('*/api/v1/offers/:offerId/files/upload-url', async ({ request, params }) => {
        const body = (await this.record(request)) as {
          folderId: string;
          fileName: string;
          sizeBytes: number;
          sha256: string;
        };
        const id = this.id('file');
        const contentType = body.fileName.endsWith('.pdf') ? 'application/pdf' : 'text/plain';
        this.files.set(id, {
          id,
          offerId: String(params.offerId),
          folderId: body.folderId,
          fileName: body.fileName,
          contentType,
          sizeBytes: body.sizeBytes,
          sha256: body.sha256,
          status: 'Pending',
          uploadedAt: null,
          uploadedFrom: 'Web',
        });
        return HttpResponse.json({
          fileId: id,
          uploadUrl: `https://storage.test/user-files/${id}?sig=test`,
          expiresAt: this.now(),
          requiredHeaders: { 'Content-Type': contentType },
        });
      }),

      http.put('https://storage.test/user-files/:id', async ({ request, params }) => {
        await this.record(request);
        const file = this.files.get(String(params.id));
        if (!file || !request.headers.get('Content-Type')) {
          return new HttpResponse(null, { status: 400 });
        }

        this.stored.add(file.id);
        return new HttpResponse(null, { status: 201 });
      }),

      http.post('*/api/v1/files/:id/confirm', async ({ request, params }) => {
        await this.record(request);
        const file = this.files.get(String(params.id));
        if (!file) return problem(404, 'file_not_found');
        if (!this.stored.has(file.id)) return problem(400, 'file_not_uploaded');
        file.status = 'Available';
        file.uploadedAt = this.now();
        return HttpResponse.json(file);
      }),

      http.get('*/api/v1/files/:id/download-url', async ({ request, params }) => {
        await this.record(request);
        return this.files.has(String(params.id))
          ? HttpResponse.json({
              url: `https://storage.test/user-files/${String(params.id)}?read=1`,
              expiresAt: this.now(),
            })
          : problem(404, 'file_not_found');
      }),

      http.delete('*/api/v1/files/:id', async ({ request, params }) => {
        await this.record(request);
        return this.files.delete(String(params.id))
          ? new HttpResponse(null, { status: 204 })
          : problem(404, 'file_not_found');
      }),

      http.post('*/api/v1/offers/:offerId/folders', async ({ request, params }) => {
        const body = (await this.record(request)) as { name: string };
        const stored = this.offers.get(String(params.offerId));
        if (!stored) return problem(404, 'offer_not_found');
        const folder = {
          id: this.id('folder'),
          parentId: null,
          name: body.name,
          kind: 'Custom' as const,
          sortOrder: stored.offer.folders.length,
        };
        stored.offer.folders.push(folder);
        return HttpResponse.json(folder, { status: 201 });
      }),

      http.post('*/api/v1/ai/extract-offer', async ({ request }) => {
        await this.record(request);
        if (this.extractionHold) {
          await this.extractionHold;
        }

        const answer = this.extraction;
        if (answer && 'problem' in answer) {
          return HttpResponse.json(
            { status: answer.status, title: answer.problem.code, ...answer.problem },
            { status: answer.status, headers: { 'Content-Type': 'application/problem+json' } },
          );
        }

        return answer ? HttpResponse.json(answer) : problem(503, 'ai_unavailable');
      }),

      http.get('*/api/v1/ai/offers/:offerId/tailor-cv/drafts', ({ params }) =>
        HttpResponse.json(
          [...this.drafts.values()]
            .map((draft) => draft.summary)
            .filter((summary) => summary.offerId === String(params.offerId))
            .sort((a, b) => b.createdAt.localeCompare(a.createdAt)),
        ),
      ),

      http.get('*/api/v1/ai/tailor-cv/drafts/:draftId', ({ params }) => {
        const draft = this.drafts.get(String(params.draftId));
        return draft
          ? HttpResponse.json({ draft: draft.summary, tailoring: draft.tailoring })
          : problem(404, 'tailoring_draft_not_found');
      }),

      http.delete('*/api/v1/ai/tailor-cv/drafts/:draftId', async ({ request, params }) => {
        await this.record(request);
        return this.drafts.delete(String(params.draftId))
          ? new HttpResponse(null, { status: 204 })
          : problem(404, 'tailoring_draft_not_found');
      }),

      http.post('*/api/v1/ai/offers/:offerId/tailor-cv', async ({ request, params }) => {
        await this.record(request);
        if (!this.offers.has(String(params.offerId))) {
          return problem(404, 'offer_not_found');
        }

        const answer = this.tailoring;
        if (answer && 'problem' in answer) {
          return HttpResponse.json(
            { status: answer.status, title: answer.problem.code, ...answer.problem },
            { status: answer.status, headers: { 'Content-Type': 'application/problem+json' } },
          );
        }

        return answer ? HttpResponse.json(answer) : problem(503, 'ai_unavailable');
      }),

      http.get('*/api/v1/stats/funnel', async ({ request }) => {
        await this.record(request);
        const all = [...this.offers.values()];
        const applied = all.filter((s) => s.offer.stage !== 'Saved').length;
        return HttpResponse.json({
          totalOffers: all.length,
          applied,
          inProgress: all.filter((s) => ACTIVE.has(s.offer.stage)).length,
          responseRate: applied ? 0.5 : null,
          funnel: (
            [
              'Applied',
              'HrContact',
              'RecruitmentTask',
              'TechnicalInterview',
              'FinalStage',
              'JobOffer',
            ] as const
          ).map((stage, index) => ({ stage, reached: Math.max(0, applied - index) })),
          current: STAGES.map((stage) => ({
            stage: stage.id,
            count: all.filter((s) => s.offer.stage === stage.id).length,
          })),
          timeInStage: applied ? [{ stage: 'Applied', averageDays: 4.5, samples: 2 }] : [],
        });
      }),
    ];
  }
}
