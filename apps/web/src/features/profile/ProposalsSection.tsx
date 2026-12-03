import { useState, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { buttonClass, inputClass, primaryClass } from '../../shared/ui/styles';
import {
  useApproveAllNewProposals,
  useApproveProposal,
  useDropProposal,
  useMergeProposal,
  useProposalsInbox,
  useProposeFromPdf,
  MAX_PDF_BYTES,
  type ProfileProposal,
  type ProposeFromDocumentResult,
} from './proposalsApi';

interface EditDraft {
  id: string;
  kind: ProfileProposal['kind'];
  name: string;
  note: string;
  link: string;
  tech: string;
  descriptionEn: string;
  descriptionPl: string;
  original: ProfileProposal;
}

function toSafeUrl(url: string | null | undefined): string | null {
  if (!url) {
    return null;
  }
  try {
    const parsed = new URL(url);
    return parsed.protocol === 'https:' || parsed.protocol === 'http:' ? parsed.toString() : null;
  } catch {
    return null;
  }
}

/** The facts of a position, school, certificate or language, in one line. */
function documentDetails(item: ProfileProposal, bullets: (count: number) => string): string | null {
  const period = (start?: string | null, end?: string | null) =>
    start || end ? [start, end].filter(Boolean).join(' – ') : null;
  const parts = item.experience
    ? [
        item.experience.location,
        period(item.experience.start, item.experience.end),
        item.experience.tech,
        item.experience.bullets.length > 0 ? bullets(item.experience.bullets.length) : null,
      ]
    : item.education
      ? [
          period(item.education.start, item.education.end),
          item.education.location,
          item.education.description,
        ]
      : item.certification
        ? [item.certification.issuer, item.certification.date]
        : item.language
          ? [item.language.level]
          : [];
  const shown = parts.filter((p): p is string => Boolean(p));
  return shown.length > 0 ? shown.join(' · ') : null;
}

function AddFromPdf({ onStatus }: { onStatus: (message: string) => void }) {
  const { t } = useTranslation();
  const propose = useProposeFromPdf();

  const summary = (result: ProposeFromDocumentResult) => {
    const done = t('proposals.pdf.done', {
      created: result.created.length,
      saved: result.autoSaved.length,
      known: result.skippedIdentical + result.skippedPending,
      refused: result.refused.length,
    });
    return result.unknownSkills.length > 0
      ? `${done} ${t('proposals.pdf.unknownSkills', { names: result.unknownSkills.join(', ') })}`
      : done;
  };

  return (
    <div className="space-y-1">
      <label htmlFor="proposal-pdf" className="block text-sm font-medium text-slate-900">
        {t('proposals.addFromPdf')}
      </label>
      <input
        id="proposal-pdf"
        type="file"
        accept="application/pdf,.pdf"
        disabled={propose.isPending}
        aria-describedby="proposal-pdf-hint"
        className="block text-sm"
        onChange={(event) => {
          const file = event.currentTarget.files?.[0];
          event.currentTarget.value = '';
          if (!file) {
            return;
          }
          if (file.size > MAX_PDF_BYTES) {
            onStatus(t('error.document_too_large'));
            return;
          }
          onStatus(t('proposals.pdf.reading'));
          propose.mutate(file, {
            onSuccess: (result) => {
              onStatus(summary(result));
            },
            onError: (err) => {
              onStatus(t(errorKey(err)));
            },
          });
        }}
      />
      <p id="proposal-pdf-hint" className="max-w-3xl text-xs text-slate-600">
        {t('proposals.addFromPdfHint')}
      </p>
    </div>
  );
}

export function ProposalsSection() {
  const { t } = useTranslation();
  const inbox = useProposalsInbox();
  const approve = useApproveProposal();
  const merge = useMergeProposal();
  const drop = useDropProposal();
  const approveAllNew = useApproveAllNewProposals();

  const [editing, setEditing] = useState<EditDraft | null>(null);
  const [statusMessage, setStatusMessage] = useState<string | null>(null);

  const busy = approve.isPending || merge.isPending || drop.isPending || approveAllNew.isPending;

  if (inbox.isPending) {
    return <p>{t('cvs.loading')}</p>;
  }

  if (inbox.isError) {
    return (
      <div role="alert" className="flex flex-wrap items-center gap-3">
        <p className="text-red-700">{t(errorKey(inbox.error))}</p>
        <button
          type="button"
          className={buttonClass}
          onClick={() => {
            void inbox.refetch();
          }}
        >
          {t('cvs.retry')}
        </button>
      </div>
    );
  }

  const { pending, autoSaved } = inbox.data;
  const hasNew = pending.some((item) => item.match === 'New');

  const startEdit = (item: ProfileProposal) => {
    setEditing({
      id: item.id,
      kind: item.kind,
      name: item.project?.name ?? item.skill?.name ?? item.title,
      note: item.skill?.note ?? '',
      link: item.project?.link ?? '',
      tech: item.project?.tech ?? '',
      descriptionEn: item.project?.descriptionEn ?? '',
      descriptionPl: item.project?.descriptionPl ?? '',
      original: item,
    });
  };

  const handleSaveEdit = (event: SyntheticEvent) => {
    event.preventDefault();
    if (!editing?.name.trim()) {
      return;
    }

    const trimmedName = editing.name.trim();
    const editPayload =
      editing.kind === 'Project' && editing.original.project
        ? {
            project: {
              ...editing.original.project,
              name: trimmedName,
              link: editing.link.trim() || null,
              tech: editing.tech.trim() || null,
              descriptionEn: editing.descriptionEn.trim() || null,
              descriptionPl: editing.descriptionPl.trim() || null,
            },
          }
        : editing.kind === 'Skill' && editing.original.skill
          ? {
              skill: {
                ...editing.original.skill,
                name: trimmedName,
                note: editing.note.trim() || null,
              },
            }
          : {};

    approve.mutate(
      { id: editing.id, edit: editPayload },
      {
        onSuccess: () => {
          setEditing(null);
          setStatusMessage(t('proposals.approved', { name: trimmedName }));
        },
        onError: (err) => {
          setStatusMessage(t(errorKey(err)));
        },
      },
    );
  };

  const matchBadge = (item: ProfileProposal) => {
    if (item.match === 'Duplicate') {
      return {
        label: t('proposals.match.Duplicate'),
        className: 'bg-amber-100 text-amber-900',
      };
    }
    if (item.match === 'Similar') {
      return {
        label: t('proposals.match.Similar', { name: item.matchedEntryName ?? '' }),
        className: 'bg-sky-100 text-sky-900',
      };
    }
    return {
      label: t('proposals.match.New'),
      className: 'bg-emerald-100 text-emerald-900',
    };
  };

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 className="text-xl font-semibold text-slate-900">{t('proposals.title')}</h2>
          <p className="mt-1 max-w-3xl text-sm text-slate-600">{t('proposals.intro')}</p>
          <div className="mt-3">
            <AddFromPdf onStatus={setStatusMessage} />
          </div>
        </div>
        {hasNew && (
          <button
            type="button"
            disabled={busy}
            className={primaryClass}
            onClick={() => {
              approveAllNew.mutate(undefined, {
                onSuccess: (res) => {
                  setStatusMessage(t('proposals.approvedAllNew', { count: res.approved }));
                },
                onError: (err) => {
                  setStatusMessage(t(errorKey(err)));
                },
              });
            }}
          >
            {t('proposals.approveAllNew')}
          </button>
        )}
      </div>

      {statusMessage && (
        <p role="status" aria-live="polite" className="text-sm text-slate-700">
          {statusMessage}
        </p>
      )}

      {editing && (
        <form
          onSubmit={handleSaveEdit}
          aria-label={t('proposals.editTitle', { name: editing.original.title })}
          className="space-y-3 rounded-lg border border-slate-300 bg-white p-4 shadow-xs"
        >
          <h3 className="text-base font-semibold text-slate-900">
            {t('proposals.editTitle', { name: editing.original.title })}
          </h3>
          <div>
            <label
              htmlFor="proposal-edit-name"
              className="block text-sm font-medium text-slate-700"
            >
              {t('proposals.field.name')}
            </label>
            <input
              id="proposal-edit-name"
              type="text"
              required
              maxLength={200}
              value={editing.name}
              onChange={(e) => {
                setEditing({ ...editing, name: e.target.value });
              }}
              className={`mt-1 ${inputClass}`}
            />
          </div>

          {editing.kind === 'Skill' && (
            <div>
              <label
                htmlFor="proposal-edit-note"
                className="block text-sm font-medium text-slate-700"
              >
                {t('proposals.field.note')}
              </label>
              <input
                id="proposal-edit-note"
                type="text"
                maxLength={300}
                value={editing.note}
                onChange={(e) => {
                  setEditing({ ...editing, note: e.target.value });
                }}
                className={`mt-1 ${inputClass}`}
              />
            </div>
          )}

          {editing.kind === 'Project' && (
            <>
              <div>
                <label
                  htmlFor="proposal-edit-link"
                  className="block text-sm font-medium text-slate-700"
                >
                  {t('proposals.field.link')}
                </label>
                <input
                  id="proposal-edit-link"
                  type="url"
                  maxLength={500}
                  value={editing.link}
                  onChange={(e) => {
                    setEditing({ ...editing, link: e.target.value });
                  }}
                  className={`mt-1 ${inputClass}`}
                />
              </div>
              <div>
                <label
                  htmlFor="proposal-edit-tech"
                  className="block text-sm font-medium text-slate-700"
                >
                  {t('proposals.field.tech')}
                </label>
                <input
                  id="proposal-edit-tech"
                  type="text"
                  maxLength={1000}
                  value={editing.tech}
                  onChange={(e) => {
                    setEditing({ ...editing, tech: e.target.value });
                  }}
                  className={`mt-1 ${inputClass}`}
                />
              </div>
              <div>
                <label
                  htmlFor="proposal-edit-desc-en"
                  className="block text-sm font-medium text-slate-700"
                >
                  {t('proposals.field.descriptionEn')}
                </label>
                <textarea
                  id="proposal-edit-desc-en"
                  rows={2}
                  maxLength={2000}
                  value={editing.descriptionEn}
                  onChange={(e) => {
                    setEditing({ ...editing, descriptionEn: e.target.value });
                  }}
                  className={`mt-1 ${inputClass}`}
                />
              </div>
              <div>
                <label
                  htmlFor="proposal-edit-desc-pl"
                  className="block text-sm font-medium text-slate-700"
                >
                  {t('proposals.field.descriptionPl')}
                </label>
                <textarea
                  id="proposal-edit-desc-pl"
                  rows={2}
                  maxLength={2000}
                  value={editing.descriptionPl}
                  onChange={(e) => {
                    setEditing({ ...editing, descriptionPl: e.target.value });
                  }}
                  className={`mt-1 ${inputClass}`}
                />
              </div>
            </>
          )}

          <div className="flex flex-wrap gap-2">
            <button type="submit" disabled={busy} className={primaryClass}>
              {t('proposals.saveAndApprove')}
            </button>
            <button
              type="button"
              disabled={busy}
              className={buttonClass}
              onClick={() => {
                setEditing(null);
              }}
            >
              {t('proposals.cancelEdit')}
            </button>
          </div>
        </form>
      )}

      {pending.length === 0 ? (
        <p className="text-sm text-slate-600">{t('proposals.empty')}</p>
      ) : (
        <ul className="space-y-3">
          {pending.map((item) => {
            const badge = matchBadge(item);
            const safeUrl = toSafeUrl(item.sourceUrl);
            const canMerge = item.match !== 'New' && Boolean(item.matchedEntryId);

            return (
              <li
                key={item.id}
                className="rounded-lg border border-slate-200 bg-white p-4 shadow-xs"
              >
                <div className="flex flex-wrap items-center gap-2 text-xs">
                  <span className="rounded bg-slate-100 px-2 py-0.5 font-medium text-slate-700">
                    {t(`proposals.kind.${item.kind}`)}
                  </span>
                  <span className={`rounded px-2 py-0.5 font-medium ${badge.className}`}>
                    {badge.label}
                  </span>
                  {safeUrl ? (
                    <a
                      href={safeUrl}
                      target="_blank"
                      rel="noreferrer"
                      className="text-slate-600 underline hover:text-slate-900"
                    >
                      {item.sourceLabel}
                    </a>
                  ) : (
                    <span className="text-slate-600">{item.sourceLabel}</span>
                  )}
                </div>

                <h3 className="mt-2 text-base font-semibold text-slate-900">{item.title}</h3>
                <p className="mt-1 text-xs text-slate-600">{item.evidence}</p>

                {item.project && (
                  <div className="mt-2 space-y-1 text-sm text-slate-700">
                    {(item.project.descriptionEn ?? item.project.descriptionPl) && (
                      <p>{item.project.descriptionEn ?? item.project.descriptionPl}</p>
                    )}
                    {item.project.tech && (
                      <p className="text-xs text-slate-600">{item.project.tech}</p>
                    )}
                  </div>
                )}

                {documentDetails(item, (count) => t('proposals.bulletCount', { count })) && (
                  <p className="mt-2 text-sm text-slate-700">
                    {documentDetails(item, (count) => t('proposals.bulletCount', { count }))}
                  </p>
                )}

                {item.warnings.length > 0 && (
                  <p className="mt-2 text-xs text-amber-800">
                    {item.warnings.map((w) => w.value).join(', ')}
                  </p>
                )}

                <div className="mt-3 flex flex-wrap gap-2">
                  <button
                    type="button"
                    disabled={busy}
                    className={primaryClass}
                    onClick={() => {
                      approve.mutate(
                        { id: item.id },
                        {
                          onSuccess: () => {
                            setStatusMessage(t('proposals.approved', { name: item.title }));
                          },
                          onError: (err) => {
                            setStatusMessage(t(errorKey(err)));
                          },
                        },
                      );
                    }}
                  >
                    {t('proposals.approve')}
                  </button>
                  {(item.kind === 'Skill' || item.kind === 'Project') && (
                    <button
                      type="button"
                      disabled={busy}
                      className={buttonClass}
                      onClick={() => {
                        startEdit(item);
                      }}
                    >
                      {t('proposals.edit')}
                    </button>
                  )}
                  {canMerge && (
                    <button
                      type="button"
                      disabled={busy}
                      className={buttonClass}
                      onClick={() => {
                        merge.mutate(item.id, {
                          onSuccess: () => {
                            setStatusMessage(t('proposals.merged', { name: item.title }));
                          },
                          onError: (err) => {
                            setStatusMessage(t(errorKey(err)));
                          },
                        });
                      }}
                    >
                      {t('proposals.merge')}
                    </button>
                  )}
                  <button
                    type="button"
                    disabled={busy}
                    className={buttonClass}
                    onClick={() => {
                      drop.mutate(item.id, {
                        onSuccess: () => {
                          setStatusMessage(t('proposals.dropped', { name: item.title }));
                        },
                        onError: (err) => {
                          setStatusMessage(t(errorKey(err)));
                        },
                      });
                    }}
                  >
                    {t('proposals.drop')}
                  </button>
                </div>
              </li>
            );
          })}
        </ul>
      )}

      {autoSaved.length > 0 && (
        <section aria-labelledby="saved-by-claude-heading" className="space-y-2 pt-4">
          <h3 id="saved-by-claude-heading" className="text-lg font-semibold text-slate-900">
            {t('proposals.savedByClaude')}
          </h3>
          <p className="text-xs text-slate-600">{t('proposals.savedByClaudeHint')}</p>
          <ul className="space-y-2">
            {autoSaved.map((item) => (
              <li
                key={item.id}
                className="rounded-lg border border-slate-200 bg-slate-50 p-3 text-sm"
              >
                <div className="flex flex-wrap items-center gap-2">
                  <span className="rounded bg-white px-2 py-0.5 text-xs font-medium text-slate-700">
                    {t(`proposals.kind.${item.kind}`)}
                  </span>
                  <span className="font-medium text-slate-900">{item.title}</span>
                </div>
                <p className="mt-1 text-xs text-slate-600">{item.evidence}</p>
              </li>
            ))}
          </ul>
        </section>
      )}
    </div>
  );
}
