import { toDocument, type CvState } from '@jmac/cv-engine';
import { useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { diffCvVersions, type ChangedLine, type CvChange } from '../../../shared/cvDiff';
import { focusCvField, pathToBackendPlace, resolveCurrentPath } from '../fieldTarget';
import type { TechnologyWarning, VersionDiffGroup, VersionSummary } from '../useCvChanges';

interface ChangesPanelProps {
  currentVersionNo: number;
  savedCv: CvState;
  savedName: string;
  currentCv: CvState;
  currentName: string;
  dirty: boolean;
  groups: VersionDiffGroup[];
  remaining: number;
  loadingList: boolean;
  error: unknown;
  restoringVersion: number | null;
  onLoadOlder: () => void;
  onRetry: () => void;
  onRestore: (versionNo: number) => void;
  onClose: (returnFocus?: boolean) => void;
}

/** Up to this width the panel covers the whole screen (the same breakpoint as in editor.css). */
const SHEET_MAX_WIDTH = 900;

const FOCUSABLE_SELECTOR =
  'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])';

function authorLabelKey(createdBy: VersionSummary['createdBy']): string {
  switch (createdBy) {
    case 'Ai':
      return 'changes.author.ai';
    case 'Restore':
      return 'changes.author.restore';
    case 'Import':
    case 'User':
      return 'changes.author.user';
  }
}

function formatWhen(iso: string, language: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) {
    return iso;
  }
  return new Intl.DateTimeFormat(language === 'pl' ? 'pl-PL' : 'en-GB', {
    dateStyle: 'short',
    timeStyle: 'short',
  }).format(date);
}

function warningsForChange(change: CvChange, warnings: TechnologyWarning[]): string[] {
  if (warnings.length === 0 || change.kind === 'removed') {
    return [];
  }

  const place = pathToBackendPlace(change.path);
  const prefix = `${place}.`;
  const tech = new Set<string>();
  for (const warning of warnings) {
    if (warning.place === place || (change.kind === 'added' && warning.place.startsWith(prefix))) {
      for (const name of warning.technologies) {
        tech.add(name);
      }
    }
  }
  return [...tech];
}

function DiffLines({ lines }: { lines: ChangedLine[] }) {
  return (
    <div className="change-diff">
      {lines.map((line, lineIndex) => (
        <div key={lineIndex} className="change-line">
          {line.parts.map((part, partIndex) => {
            if (part.status === 'removed') {
              return (
                <del key={partIndex} className="diff-del">
                  {part.text}
                </del>
              );
            }
            if (part.status === 'added') {
              return (
                <ins key={partIndex} className="diff-ins">
                  {part.text}
                </ins>
              );
            }
            return <span key={partIndex}>{part.text}</span>;
          })}
        </div>
      ))}
    </div>
  );
}

function ChangeRow({
  change,
  targetPath,
  warnings,
  onSelect,
}: {
  change: CvChange;
  targetPath: string[] | null;
  warnings: string[];
  onSelect: (path: string[]) => void;
}) {
  const { t } = useTranslation();
  const kindLabel =
    change.kind === 'added'
      ? t('changes.kind.added')
      : change.kind === 'removed'
        ? t('changes.kind.removed')
        : change.kind === 'moved'
          ? t('changes.kind.moved')
          : null;

  const body = (
    <>
      <div className="change-head">
        <span className="change-place">{change.placeLabel}</span>
        {kindLabel && <span className={`change-kind change-kind-${change.kind}`}>{kindLabel}</span>}
      </div>
      {change.kind === 'moved' && change.movedFrom !== undefined && change.movedTo !== undefined ? (
        <p className="change-note-inline">
          {t('changes.movedDetail', { from: change.movedFrom, to: change.movedTo })}
        </p>
      ) : change.lines.length > 0 ? (
        <DiffLines lines={change.lines} />
      ) : change.before || change.after ? (
        <div className="change-diff">
          {change.before && <del className="diff-del">{change.before}</del>}
          {change.before && change.after && ' '}
          {change.after && <ins className="diff-ins">{change.after}</ins>}
        </div>
      ) : null}
      {warnings.length > 0 && (
        <p className="change-warning" role="note">
          <span aria-hidden="true">⚠ </span>
          {t('changes.outsideSkills', { tech: warnings.join(', ') })}
        </p>
      )}
    </>
  );

  if (targetPath) {
    return (
      <li className="change-item">
        <button
          type="button"
          className="change-btn"
          onClick={() => {
            onSelect(targetPath);
          }}
        >
          {body}
        </button>
      </li>
    );
  }

  return <li className="change-item change-static">{body}</li>;
}

/** Right-side Changes panel showing unsaved edits and saved CV versions newest first. */
export function ChangesPanel({
  currentVersionNo,
  savedCv,
  savedName,
  currentCv,
  currentName,
  dirty,
  groups,
  remaining,
  loadingList,
  error,
  restoringVersion,
  onLoadOlder,
  onRetry,
  onRestore,
  onClose,
}: ChangesPanelProps) {
  const { t, i18n } = useTranslation();
  const [collapsed, setCollapsed] = useState<Record<number, boolean>>({});
  const panelRef = useRef<HTMLElement>(null);
  const closeBtnRef = useRef<HTMLButtonElement>(null);

  // Below 1280 px the panel is an overlay: move focus inside on open and return it to the Changes
  // button on Escape or Close. On a phone it covers everything, so Tab stays inside; the wider
  // drawer leaves the form beside it in use, so Tab goes its usual way there.
  useEffect(() => {
    if (window.innerWidth < 1280) {
      closeBtnRef.current?.focus();
    }

    const onKeyDown = (event: KeyboardEvent) => {
      if (window.innerWidth >= 1280) {
        return;
      }

      if (event.key === 'Escape') {
        event.preventDefault();
        onClose(true);
        return;
      }

      if (event.key === 'Tab' && panelRef.current && window.innerWidth <= SHEET_MAX_WIDTH) {
        // The question about a conflict lies above the sheet: Tab goes round both.
        const areas = [
          panelRef.current,
          ...document.querySelectorAll<HTMLElement>('[role="alertdialog"]'),
        ]
          .map((area) => [...area.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR)])
          .filter((area) => area.length > 0);
        const active = document.activeElement as HTMLElement | null;
        const at = areas.findIndex((area) => active !== null && area.includes(active));
        const edge = event.shiftKey ? areas[at]?.[0] : areas[at]?.at(-1);
        if (at >= 0 && active !== edge) {
          return;
        }

        const next = event.shiftKey
          ? areas.at(at < 0 ? -1 : at - 1)
          : areas[(at + 1) % areas.length];
        event.preventDefault();
        (event.shiftKey ? next?.at(-1) : next?.[0])?.focus();
      }
    };

    window.addEventListener('keydown', onKeyDown);
    return () => {
      window.removeEventListener('keydown', onKeyDown);
    };
  }, [onClose]);

  const unsavedChanges = useMemo<CvChange[]>(() => {
    if (!dirty) {
      return [];
    }
    const translate = (key: string, vars?: Record<string, string | number>) =>
      vars ? t(key, vars) : t(key);
    const list = diffCvVersions(
      toDocument(savedCv) as unknown as Record<string, unknown>,
      toDocument(currentCv) as unknown as Record<string, unknown>,
      translate,
    );
    if (savedName !== currentName) {
      list.unshift({
        path: [],
        place: [t('cloud.name')],
        placeLabel: t('cloud.name'),
        kind: 'changed',
        before: savedName,
        after: currentName,
        lines: [],
      });
    }
    return list;
  }, [dirty, savedCv, currentCv, savedName, currentName, t]);

  const handleSelectField = (path: string[]) => {
    if (window.innerWidth < 1280) {
      onClose(false);
    }
    focusCvField(path);
  };

  return (
    <aside
      ref={panelRef}
      id="changes-panel"
      className="changes-panel"
      aria-label={t('changes.title')}
    >
      <div className="changes-header">
        <h2 className="changes-title">{t('changes.title')}</h2>
        <button
          ref={closeBtnRef}
          type="button"
          className="btn small ghost"
          aria-label={t('changes.close')}
          onClick={() => {
            onClose(true);
          }}
        >
          {t('changes.close')}
        </button>
      </div>

      <div className="changes-body">
        {dirty && (
          <section className="change-group change-group-unsaved" aria-label={t('changes.unsaved')}>
            <div className="change-group-head">
              <strong>{t('changes.unsaved')}</strong>
              <span className="change-meta">{t('changes.author.user')}</span>
            </div>
            {unsavedChanges.length === 0 ? (
              <p className="change-empty">{t('changes.noFieldDiff')}</p>
            ) : (
              <ul className="change-list">
                {unsavedChanges.map((change, index) => (
                  <ChangeRow
                    key={`unsaved-${change.kind}-${change.path.join('.')}-${String(index)}`}
                    change={change}
                    targetPath={resolveCurrentPath(change.kind, change.path, undefined, currentCv)}
                    warnings={[]}
                    onSelect={handleSelectField}
                  />
                ))}
              </ul>
            )}
          </section>
        )}

        {error !== null && (
          <div className="change-error" role="alert">
            <p>{t('changes.loadFailed')}</p>
            <button type="button" className="btn small" onClick={onRetry}>
              {t('cvs.retry')}
            </button>
          </div>
        )}

        {loadingList && groups.length === 0 && error === null && (
          <p className="change-empty">{t('cvs.loading')}</p>
        )}

        {!loadingList && groups.length === 0 && error === null && (
          <p className="change-empty">{t('changes.empty')}</p>
        )}

        {groups.map(({ version, content, changes, warnings, loading, failed }) => {
          const isOpen = collapsed[version.versionNo] !== true;
          const isCurrent = version.versionNo === currentVersionNo;
          const matchedWarnings = new Set<string>();
          for (const change of changes) {
            for (const name of warningsForChange(change, warnings)) {
              matchedWarnings.add(name);
            }
          }
          const unmatchedTech = [
            ...new Set(
              warnings.flatMap((w) => w.technologies).filter((name) => !matchedWarnings.has(name)),
            ),
          ];

          return (
            <section
              key={version.id}
              className={`change-group${isCurrent ? ' is-current' : ''}`}
              aria-label={t('changes.versionHeading', { n: version.versionNo })}
            >
              <div className="change-group-head">
                <button
                  type="button"
                  className="change-group-toggle"
                  aria-expanded={isOpen}
                  onClick={() => {
                    setCollapsed((prev) => ({
                      ...prev,
                      [version.versionNo]: isOpen,
                    }));
                  }}
                >
                  <span className="change-version-title">
                    {t('changes.versionHeading', { n: version.versionNo })}
                  </span>
                  <span className="change-meta">
                    {t(authorLabelKey(version.createdBy))} ·{' '}
                    {formatWhen(version.createdAt, i18n.language)}
                  </span>
                </button>
              </div>

              {version.changeNote && <p className="change-version-note">{version.changeNote}</p>}

              {isOpen && (
                <div className="change-group-content">
                  {version.versionNo === 1 ? (
                    <p className="change-empty">{t('changes.firstVersion')}</p>
                  ) : failed ? (
                    <div className="change-error" role="alert">
                      <p>{t('changes.versionLoadFailed')}</p>
                      <button type="button" className="btn small" onClick={onRetry}>
                        {t('cvs.retry')}
                      </button>
                    </div>
                  ) : loading ? (
                    <p className="change-empty">{t('cvs.loading')}</p>
                  ) : changes.length === 0 ? (
                    <p className="change-empty">{t('changes.noFieldDiff')}</p>
                  ) : (
                    <ul className="change-list">
                      {changes.map((change, index) => (
                        <ChangeRow
                          key={`${String(version.versionNo)}-${change.kind}-${change.path.join('.')}-${String(index)}`}
                          change={change}
                          targetPath={resolveCurrentPath(
                            change.kind,
                            change.path,
                            content,
                            currentCv,
                          )}
                          warnings={warningsForChange(change, warnings)}
                          onSelect={handleSelectField}
                        />
                      ))}
                    </ul>
                  )}

                  {unmatchedTech.length > 0 && (
                    <p className="change-warning" role="note">
                      <span aria-hidden="true">⚠ </span>
                      {t('changes.outsideSkills', { tech: unmatchedTech.join(', ') })}
                    </p>
                  )}

                  {!isCurrent && (
                    <div className="change-group-actions">
                      <button
                        type="button"
                        className="btn small"
                        disabled={restoringVersion !== null}
                        onClick={() => {
                          onRestore(version.versionNo);
                        }}
                      >
                        {t('changes.restore')}
                      </button>
                    </div>
                  )}
                </div>
              )}
            </section>
          );
        })}

        {remaining > 0 && (
          <div className="changes-more">
            <button type="button" className="btn small" onClick={onLoadOlder}>
              {t('changes.loadOlder', { n: Math.min(20, remaining) })}
            </button>
          </div>
        )}
      </div>
    </aside>
  );
}
