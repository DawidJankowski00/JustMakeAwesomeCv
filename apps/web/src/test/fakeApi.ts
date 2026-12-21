import type { Schemas } from '@jmac/api-client';
import { http, HttpResponse, type JsonBodyType } from 'msw';

type CvResponse = Schemas['CvResponse'];
type CvVersionAuthor = Schemas['CvVersionAuthor'];

interface Version {
  id: string;
  versionNo: number;
  createdBy: CvVersionAuthor;
  changeNote: string | null;
  createdAt: string;
  content: unknown;
  /** The earlier version an undo or a redo brought back. */
  standsForVersionNo: number | null;
}

interface StoredCv {
  id: string;
  name: string;
  isMaster: boolean;
  sourceOfferId: string | null;
  rowVersion: number;
  createdAt: string;
  updatedAt: string;
  versions: Version[];
}

const problem = (status: number, code: string) =>
  HttpResponse.json(
    { status, title: code, code },
    {
      status,
      headers: { 'Content-Type': 'application/problem+json' },
    },
  );

const settingsOf = (content: unknown) => {
  const settings =
    typeof content === 'object' && content !== null && 'settings' in content
      ? (content.settings as Record<string, unknown>)
      : {};
  return {
    language: settings.lang === 'pl' ? 'pl' : 'en',
    templateId: typeof settings.template === 'string' ? settings.template : 'awesome',
  };
};

/**
 * In-memory fake of the CV endpoints of the API (same paths, ETags, If-Match, idempotency keys and
 * Problem Details codes), for screen tests with MSW.
 */
export class FakeCvApi {
  readonly cvs = new Map<string, StoredCv>();
  readonly requests: { method: string; path: string; headers: Headers; body: unknown }[] = [];
  /** Like the API: a key replays its first response, but only for the same request body. */
  private readonly idempotent = new Map<
    string,
    { request: string; status: number; body: JsonBodyType }
  >();
  private readonly warnings = new Map<string, Schemas['CvTechnologyWarning'][]>();
  private nextId = 1;
  private clock = Date.parse('2026-11-01T10:00:00Z');

  /** Adds a CV with one version per given content (the last one is current). */
  seed(name: string, ...contents: unknown[]): StoredCv {
    const cv: StoredCv = {
      id: `cv-${String(this.nextId++)}`,
      name,
      isMaster: false,
      sourceOfferId: null,
      rowVersion: 1,
      createdAt: this.now(),
      updatedAt: this.now(),
      versions: [],
    };
    for (const content of contents) {
      this.addVersion(cv, content, 'User', null);
    }

    this.cvs.set(cv.id, cv);
    return cv;
  }

  /** Adds a CV made by AI, for an offer when its ID is given. */
  seedGenerated(name: string, content: unknown, sourceOfferId: string | null = null): StoredCv {
    const cv = this.seed(name);
    this.addVersion(cv, content, 'Ai', null);
    cv.sourceOfferId = sourceOfferId;
    return cv;
  }

  /** Simulates a save from another device or MCP client. */
  changeElsewhere(
    id: string,
    content: unknown,
    name?: string,
    by: CvVersionAuthor = 'User',
    note: string | null = null,
  ): void {
    const cv = this.cvs.get(id);
    if (cv) {
      if (name !== undefined) {
        cv.name = name;
      }
      this.addVersion(cv, content, by, note);
    }
  }

  /** Sets technology warnings returned by GET /cvs/:id/versions/:no/warnings. */
  setWarnings(id: string, versionNo: number, list: Schemas['CvTechnologyWarning'][]): void {
    this.warnings.set(`${id}:${String(versionNo)}`, list);
  }

  current(id: string): Version | undefined {
    return this.cvs.get(id)?.versions.at(-1);
  }

  private now(): string {
    this.clock += 60_000;
    return new Date(this.clock).toISOString();
  }

  /** Like the API: an undo or a redo stands for an earlier version, other versions are changes. */
  private stepTarget(cv: StoredCv, step: 'undo' | 'redo'): Version | undefined {
    const at = (no: number) => cv.versions.find((v) => v.versionNo === no);
    const position = (v: Version) => v.standsForVersionNo ?? v.versionNo;
    const current = cv.versions.at(-1);
    if (!current) {
      return undefined;
    }

    if (step === 'undo') {
      const before = at(position(current) - 1);
      return before && at(position(before));
    }

    return current.standsForVersionNo === null
      ? undefined
      : cv.versions.findLast((change) => {
          const before = at(change.versionNo - 1);
          return (
            change.standsForVersionNo === null &&
            before !== undefined &&
            position(before) === current.standsForVersionNo
          );
        });
  }

  private step(step: 'undo' | 'redo') {
    return http.post(`*/api/v1/cvs/:id/${step}`, async ({ request, params }) => {
      await this.record(request);
      const cv = this.cvs.get(String(params.id));
      if (!cv) {
        return problem(404, 'cv_not_found');
      }

      if (request.headers.get('If-Match') !== this.etag(cv)) {
        return problem(412, 'precondition_failed');
      }

      const target = this.stepTarget(cv, step);
      if (!target) {
        return problem(409, `cv_nothing_to_${step}`);
      }

      this.addVersion(cv, target.content, 'Restore', null, target.versionNo);
      return this.withETag(cv, this.response(cv));
    });
  }

  private addVersion(
    cv: StoredCv,
    content: unknown,
    by: CvVersionAuthor,
    note: string | null,
    standsForVersionNo: number | null = null,
  ) {
    const versionNo = (cv.versions.at(-1)?.versionNo ?? 0) + 1;
    cv.versions.push({
      id: `${cv.id}-v${String(versionNo)}`,
      versionNo,
      createdBy: by,
      changeNote: note,
      createdAt: this.now(),
      content: structuredClone(content),
      standsForVersionNo,
    });
    cv.rowVersion++;
    cv.updatedAt = this.now();
  }

  private etag(cv: StoredCv) {
    return `"${cv.rowVersion.toString(16).padStart(16, '0')}"`;
  }

  private response(cv: StoredCv, version: Version | undefined = cv.versions.at(-1)): CvResponse {
    const content = version?.content ?? {};
    return {
      id: cv.id,
      name: cv.name,
      ...settingsOf(content),
      isMaster: cv.isMaster,
      versionNo: version?.versionNo ?? 0,
      versionId: version?.id ?? null,
      sourceOfferId: cv.sourceOfferId,
      updatedAt: cv.updatedAt,
      content,
      generatedByAi: cv.versions[0]?.createdBy === 'Ai',
      createdAt: cv.createdAt,
      canUndo: this.stepTarget(cv, 'undo') !== undefined,
      canRedo: this.stepTarget(cv, 'redo') !== undefined,
    };
  }

  private withETag(cv: StoredCv, body: JsonBodyType, status = 200) {
    return HttpResponse.json(body, { status, headers: { ETag: this.etag(cv) } });
  }

  private makeMaster(cv: StoredCv) {
    const { language } = this.response(cv);
    for (const other of this.cvs.values()) {
      if (this.response(other).language === language) {
        other.isMaster = other.id === cv.id;
      }
    }
  }

  private async record(request: Request) {
    const body: unknown =
      request.method === 'GET' || request.method === 'DELETE'
        ? undefined
        : await request
            .clone()
            .json()
            .catch(() => undefined);
    this.requests.push({
      method: request.method,
      path: new URL(request.url).pathname,
      headers: request.headers,
      body,
    });
    return body;
  }

  handlers() {
    const base = '*/api/v1/cvs';
    return [
      this.step('undo'),
      this.step('redo'),

      http.get(base, async ({ request }) => {
        await this.record(request);
        const list = [...this.cvs.values()]
          .sort(
            (a, b) =>
              Number(b.isMaster) - Number(a.isMaster) || b.updatedAt.localeCompare(a.updatedAt),
          )
          .map((cv) => {
            const {
              id,
              name,
              language,
              templateId,
              isMaster,
              versionNo,
              sourceOfferId,
              updatedAt,
              generatedByAi,
              createdAt,
            } = this.response(cv);
            return {
              id,
              name,
              language,
              templateId,
              isMaster,
              currentVersionNo: versionNo,
              sourceOfferId,
              updatedAt,
              generatedByAi,
              createdAt,
            };
          });
        return HttpResponse.json(list);
      }),

      http.post(base, async ({ request }) => {
        const body = (await this.record(request)) as {
          name: string;
          content: unknown;
          isMaster?: boolean;
        };
        const key = request.headers.get('Idempotency-Key') ?? '';
        const replay = this.idempotent.get(key);
        if (replay) {
          return replay.request === JSON.stringify(body)
            ? HttpResponse.json(replay.body, { status: replay.status })
            : problem(422, 'idempotency_key_reused');
        }

        const cv = this.seed(body.name, body.content);
        if (body.isMaster) {
          this.makeMaster(cv);
        }

        const created = this.response(cv);
        this.idempotent.set(key, { request: JSON.stringify(body), status: 201, body: created });
        return this.withETag(cv, created, 201);
      }),

      http.get(`${base}/:id`, async ({ request, params }) => {
        await this.record(request);
        const cv = this.cvs.get(String(params.id));
        if (!cv) {
          return problem(404, 'cv_not_found');
        }

        const ifNoneMatch = request.headers.get('If-None-Match');
        if (ifNoneMatch && ifNoneMatch === this.etag(cv)) {
          return new HttpResponse(null, { status: 304, headers: { ETag: this.etag(cv) } });
        }

        return this.withETag(cv, this.response(cv));
      }),

      http.put(`${base}/:id`, async ({ request, params }) => {
        const body = (await this.record(request)) as { name: string | null; content: unknown };
        const cv = this.cvs.get(String(params.id));
        if (!cv) {
          return problem(404, 'cv_not_found');
        }

        const ifMatch = request.headers.get('If-Match');
        if (ifMatch && ifMatch !== this.etag(cv)) {
          return problem(412, 'precondition_failed');
        }

        cv.name = body.name ?? cv.name;
        this.addVersion(cv, body.content, 'User', null);
        return this.withETag(cv, this.response(cv));
      }),

      http.delete(`${base}/:id`, async ({ request, params }) => {
        await this.record(request);
        return this.cvs.delete(String(params.id))
          ? new HttpResponse(null, { status: 204 })
          : problem(404, 'cv_not_found');
      }),

      http.get(`${base}/:id/versions`, async ({ request, params }) => {
        await this.record(request);
        const cv = this.cvs.get(String(params.id));
        if (!cv) {
          return problem(404, 'cv_not_found');
        }

        return HttpResponse.json(
          [...cv.versions]
            .reverse()
            .map(({ id, versionNo, createdBy, changeNote, createdAt, standsForVersionNo }) => ({
              id,
              versionNo,
              createdBy,
              changeNote,
              createdAt,
              standsForVersionNo,
            })),
        );
      }),

      http.get(`${base}/:id/versions/:no`, async ({ request, params }) => {
        await this.record(request);
        const cv = this.cvs.get(String(params.id));
        const version = cv?.versions.find((v) => v.versionNo === Number(params.no));
        return cv && version
          ? HttpResponse.json(this.response(cv, version))
          : problem(404, 'cv_not_found');
      }),

      http.get(`${base}/:id/versions/:no/warnings`, async ({ request, params }) => {
        await this.record(request);
        const id = String(params.id);
        const versionNo = Number(params.no);
        const cv = this.cvs.get(id);
        const version = cv?.versions.find((v) => v.versionNo === versionNo);
        if (!cv || !version) {
          return problem(404, 'cv_not_found');
        }

        return HttpResponse.json(this.warnings.get(`${id}:${String(versionNo)}`) ?? []);
      }),

      http.post(`${base}/:id/versions/:no/restore`, async ({ request, params }) => {
        await this.record(request);
        const cv = this.cvs.get(String(params.id));
        const version = cv?.versions.find((v) => v.versionNo === Number(params.no));
        if (!cv || !version) {
          return problem(404, 'cv_not_found');
        }

        this.addVersion(
          cv,
          version.content,
          'Restore',
          `Restored version ${String(version.versionNo)}`,
        );
        return this.withETag(cv, this.response(cv));
      }),

      http.put(`${base}/masters/:language`, async ({ request, params }) => {
        const body = (await this.record(request)) as { cvId: string };
        const cv = this.cvs.get(body.cvId);
        if (!cv) {
          return problem(404, 'cv_not_found');
        }

        const language = String(params.language);
        if (this.response(cv).language !== language) {
          return problem(400, 'cv_master_language');
        }

        this.makeMaster(cv);
        return new HttpResponse(null, { status: 204 });
      }),
    ];
  }
}
