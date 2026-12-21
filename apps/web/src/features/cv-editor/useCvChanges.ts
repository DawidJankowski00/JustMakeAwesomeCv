import { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { api, unwrap, type Schemas } from '../../shared/api';
import { diffCvVersions, type CvChange } from '../../shared/cvDiff';

export type VersionSummary = Schemas['CvVersionSummary'];
export type TechnologyWarning = Schemas['CvTechnologyWarning'];

export interface VersionDiffGroup {
  version: VersionSummary;
  content?: Record<string, unknown> | undefined;
  changes: CvChange[];
  warnings: TechnologyWarning[];
  loading: boolean;
  failed: boolean;
}

const PAGE_SIZE = 20;

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

interface DetailCache {
  cvId: string;
  contents: Record<number, Record<string, unknown>>;
  failedContents: Record<number, boolean>;
  warnings: Record<number, TechnologyWarning[]>;
}

const emptyCache = (cvId: string): DetailCache => ({
  cvId,
  contents: {},
  failedContents: {},
  warnings: {},
});

/**
 * Loads the saved version history of a CV, the latest 20 versions first and older ones on demand.
 * Computes field-level diffs against each predecessor version and attaches technology warnings.
 */
export function useCvChanges(cvId: string, currentVersionNo: number, enabled: boolean) {
  const { t } = useTranslation();
  const [versionsState, setVersionsState] = useState<{
    key: string;
    versions: VersionSummary[];
    error: unknown;
  }>({ key: '', versions: [], error: null });
  const [visibleCount, setVisibleCount] = useState(PAGE_SIZE);
  const [cache, setCache] = useState<DetailCache>(() => emptyCache(cvId));
  const [tick, setTick] = useState(0);

  const listKey = `${cvId}:${String(currentVersionNo)}:${String(tick)}`;
  const activeCache = cache.cvId === cvId ? cache : emptyCache(cvId);

  const refresh = useCallback(() => {
    setCache((prev) =>
      prev.cvId === cvId ? { ...prev, failedContents: {}, warnings: {} } : emptyCache(cvId),
    );
    setTick((n) => n + 1);
  }, [cvId]);

  // Load the version list whenever the panel is enabled, the CV changes, or a new version arrives.
  useEffect(() => {
    if (!enabled) {
      return;
    }

    let cancelled = false;
    void unwrap(
      api.GET('/api/v1/cvs/{id}/versions', {
        params: { path: { id: cvId } },
      }),
    )
      .then((list) => {
        if (!cancelled) {
          setVersionsState({ key: listKey, versions: list, error: null });
        }
      })
      .catch((err: unknown) => {
        if (!cancelled) {
          setVersionsState((prev) => ({ key: listKey, versions: prev.versions, error: err }));
        }
      });

    return () => {
      cancelled = true;
    };
  }, [cvId, enabled, listKey]);

  const versions = versionsState.key.startsWith(`${cvId}:`) ? versionsState.versions : [];
  const loadingList = enabled && versionsState.key !== listKey;
  const visible = versions.slice(0, visibleCount);
  const visibleKey = visible.map((v) => v.versionNo).join(',');

  // Fetch contents + warnings only for the currently visible slice (plus one predecessor for the oldest visible).
  useEffect(() => {
    if (!enabled || visible.length === 0) {
      return;
    }

    let cancelled = false;
    const neededContents = new Set<number>();
    const neededWarnings: number[] = [];

    for (const v of visible) {
      if (!(v.versionNo in activeCache.contents) && !activeCache.failedContents[v.versionNo]) {
        neededContents.add(v.versionNo);
      }
      if (
        v.versionNo > 1 &&
        !(v.versionNo - 1 in activeCache.contents) &&
        !activeCache.failedContents[v.versionNo - 1]
      ) {
        neededContents.add(v.versionNo - 1);
      }
      if (v.versionNo > 1 && !(v.versionNo in activeCache.warnings)) {
        neededWarnings.push(v.versionNo);
      }
    }

    if (neededContents.size === 0 && neededWarnings.length === 0) {
      return;
    }

    const nextContents: Record<number, Record<string, unknown>> = {};
    const nextFailed: Record<number, boolean> = {};
    const nextWarnings: Record<number, TechnologyWarning[]> = {};

    const fetchContents = [...neededContents].map(async (versionNo) => {
      try {
        const res = await unwrap(
          api.GET('/api/v1/cvs/{id}/versions/{versionNo}', {
            params: { path: { id: cvId, versionNo } },
          }),
        );
        if (isRecord(res.content)) {
          nextContents[versionNo] = res.content;
        } else {
          nextFailed[versionNo] = true;
        }
      } catch {
        nextFailed[versionNo] = true;
      }
    });

    const fetchWarnings = neededWarnings.map(async (versionNo) => {
      try {
        const list = await unwrap(
          api.GET('/api/v1/cvs/{id}/versions/{versionNo}/warnings', {
            params: { path: { id: cvId, versionNo } },
          }),
        );
        nextWarnings[versionNo] = list;
      } catch {
        nextWarnings[versionNo] = [];
      }
    });

    void Promise.all([...fetchContents, ...fetchWarnings]).then(() => {
      if (cancelled) {
        return;
      }
      setCache((prev) => {
        const base = prev.cvId === cvId ? prev : emptyCache(cvId);
        return {
          cvId,
          contents: { ...base.contents, ...nextContents },
          failedContents: { ...base.failedContents, ...nextFailed },
          warnings: { ...base.warnings, ...nextWarnings },
        };
      });
    });

    return () => {
      cancelled = true;
    };
    // visibleKey captures the exact set of visible version numbers.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [cvId, enabled, visibleKey, tick]);

  const translate = useCallback(
    (key: string, vars?: Record<string, string | number>) => (vars ? t(key, vars) : t(key)),
    [t],
  );

  const groups: VersionDiffGroup[] = visible.map((version) => {
    if (version.versionNo <= 1) {
      return {
        version,
        content: activeCache.contents[version.versionNo],
        changes: [],
        warnings: [],
        loading: false,
        failed: false,
      };
    }

    const after = activeCache.contents[version.versionNo];
    const before = activeCache.contents[version.versionNo - 1];
    const failed =
      Boolean(activeCache.failedContents[version.versionNo]) ||
      Boolean(activeCache.failedContents[version.versionNo - 1]);
    const warnings = activeCache.warnings[version.versionNo] ?? [];
    if (failed) {
      return { version, changes: [], warnings, loading: false, failed: true };
    }
    if (!after || !before) {
      return { version, changes: [], warnings, loading: true, failed: false };
    }

    return {
      version,
      content: after,
      changes: diffCvVersions(before, after, translate),
      warnings,
      loading: false,
      failed: false,
    };
  });

  const remaining = Math.max(0, versions.length - visibleCount);
  const loadOlder = useCallback(() => {
    setVisibleCount((count) => count + PAGE_SIZE);
  }, []);

  return {
    groups,
    totalCount: versions.length,
    remaining,
    loadingList,
    error: versionsState.key === listKey ? versionsState.error : null,
    loadOlder,
    refresh,
  };
}
