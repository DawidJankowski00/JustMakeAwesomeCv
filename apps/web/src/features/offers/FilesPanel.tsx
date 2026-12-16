import { useCallback, useEffect, useId, useRef, useState, type DragEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { FoldCard } from '../../shared/ui/FoldCard';
import { MoreMenu } from '../../shared/ui/MoreMenu';
import type { FileResponse, FolderResponse } from './api';
import {
  ALLOWED_EXTENSIONS,
  canPreview,
  downloadUrl,
  extensionOf,
  MAX_FILE_BYTES,
  useCreateFolder,
  useDeleteFile,
  useOfferFiles,
  useUploadFile,
} from './files';
import { buttonClass, inputClass } from './hooks';

const sizeLabel = (bytes: number) =>
  bytes >= 1024 * 1024
    ? `${(bytes / 1024 / 1024).toFixed(1)} MB`
    : `${String(Math.max(1, Math.round(bytes / 1024)))} kB`;

/** Loads a file through its signed link (blob CORS allows GET) into a local object URL. */
async function previewUrl(signedUrl: string, contentType: string): Promise<string> {
  const response = await fetch(signedUrl);
  if (!response.ok) {
    throw new Error(`Preview failed with status ${String(response.status)}.`);
  }

  return URL.createObjectURL(new Blob([await response.arrayBuffer()], { type: contentType }));
}

interface Preview {
  file: FileResponse;
  url: string;
}

function PreviewDialog({ preview, onClose }: { preview: Preview; onClose: () => void }) {
  const { t } = useTranslation();
  const close = useRef<HTMLButtonElement>(null);
  const titleId = useId();

  useEffect(() => {
    close.current?.focus();
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        onClose();
      }
    };

    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('keydown', onKey);
    };
  }, [onClose]);

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/60 p-4"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) {
          onClose();
        }
      }}
    >
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        className="flex h-full max-h-[90vh] w-full max-w-4xl flex-col rounded-xl bg-white p-4 shadow-xl"
      >
        <div className="mb-3 flex items-center justify-between gap-4">
          <h2 id={titleId} className="truncate font-semibold">
            {preview.file.fileName}
          </h2>
          <button ref={close} type="button" className={buttonClass} onClick={onClose}>
            {t('files.close')}
          </button>
        </div>
        {preview.file.contentType.startsWith('image/') ? (
          <img
            src={preview.url}
            alt={preview.file.fileName}
            className="min-h-0 flex-1 object-contain"
          />
        ) : (
          // Only PDFs get here (canPreview), typed as PDF by the API after it checked the file
          // signature, so the browser's PDF viewer renders them; a sandbox would stop that viewer.
          <iframe
            src={preview.url}
            title={preview.file.fileName}
            className="min-h-0 w-full flex-1 rounded border border-slate-200"
          />
        )}
      </div>
    </div>
  );
}

/** One folder; files can be dropped on it. An empty one takes one line. */
function FolderSection({
  offerId,
  folder,
  files,
  onDropFiles,
  onMessage,
}: {
  offerId: string;
  folder: FolderResponse;
  files: FileResponse[];
  onDropFiles: (files: File[]) => void;
  onMessage: (message: string) => void;
}) {
  const { t } = useTranslation();
  const remove = useDeleteFile(offerId);
  const [dragging, setDragging] = useState(false);
  const [preview, setPreview] = useState<Preview | null>(null);
  const closePreview = useCallback(() => {
    setPreview((current) => {
      if (current) {
        URL.revokeObjectURL(current.url);
      }

      return null;
    });
  }, []);

  const open = async (file: FileResponse, inline: boolean) => {
    try {
      const { url } = await downloadUrl(file.id);
      if (inline) {
        // Signed links download the file (Content-Disposition: attachment), so the preview shows the
        // bytes from a local blob: URL instead; the page never frames the storage host.
        setPreview({ file, url: await previewUrl(url, file.contentType) });
      } else {
        window.open(url, '_blank', 'noopener');
      }
    } catch (error) {
      onMessage(t(errorKey(error), { defaultValue: t('error.unknown') }));
    }
  };

  const onDrop = (event: DragEvent) => {
    event.preventDefault();
    setDragging(false);
    onDropFiles(Array.from(event.dataTransfer.files));
  };

  return (
    <section
      aria-label={folder.name}
      className={`rounded-lg border px-3 py-2 ${dragging ? 'border-blue-600 bg-blue-50' : 'border-slate-200'}`}
      onDragOver={(event) => {
        event.preventDefault();
        setDragging(true);
      }}
      onDragLeave={() => {
        setDragging(false);
      }}
      onDrop={onDrop}
    >
      <div className="flex items-center justify-between gap-2">
        <h3 className="min-w-0 truncate font-medium">{folder.name}</h3>
        {files.length === 0 && (
          <p className="shrink-0 text-sm text-slate-600">{t('files.empty')}</p>
        )}
      </div>
      {files.length > 0 && (
        <ul className="mt-2 divide-y divide-slate-100">
          {files.map((file) => (
            <li key={file.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
              <span className="min-w-0 truncate">
                {file.fileName}{' '}
                <span className="text-sm text-slate-500">({sizeLabel(file.sizeBytes)})</span>
              </span>
              <span className="flex gap-2">
                {canPreview(file) && (
                  <button
                    type="button"
                    className={buttonClass}
                    aria-label={`${t('files.preview')}: ${file.fileName}`}
                    onClick={() => void open(file, true)}
                  >
                    {t('files.preview')}
                  </button>
                )}
                <button
                  type="button"
                  className={buttonClass}
                  aria-label={`${t('files.download')}: ${file.fileName}`}
                  onClick={() => void open(file, false)}
                >
                  {t('files.download')}
                </button>
                <button
                  type="button"
                  className={`${buttonClass} text-red-700`}
                  aria-label={`${t('files.delete')}: ${file.fileName}`}
                  onClick={() => {
                    if (window.confirm(t('files.confirmDelete', { name: file.fileName }))) {
                      remove.mutate(file.id, {
                        onSuccess: () => {
                          onMessage(t('files.deleted', { name: file.fileName }));
                        },
                        onError: (error) => {
                          onMessage(t(errorKey(error), { defaultValue: t('error.unknown') }));
                        },
                      });
                    }
                  }}
                >
                  {t('files.delete')}
                </button>
              </span>
            </li>
          ))}
        </ul>
      )}
      {preview && <PreviewDialog preview={preview} onClose={closePreview} />}
    </section>
  );
}

/** Asks for the name of a new folder; Enter creates it, Escape gives up. */
function NewFolderForm({
  busy,
  onCreate,
  onCancel,
}: {
  busy: boolean;
  onCreate: (name: string) => void;
  onCancel: () => void;
}) {
  const { t } = useTranslation();
  const id = useId();
  const input = useRef<HTMLInputElement>(null);
  const [name, setName] = useState('');

  useEffect(() => {
    input.current?.focus();
  }, []);

  return (
    <form
      className="mt-3 flex flex-wrap items-end gap-3"
      aria-label={t('files.newFolder')}
      onSubmit={(event) => {
        event.preventDefault();
        if (name.trim()) {
          onCreate(name.trim());
        }
      }}
      onKeyDown={(event) => {
        if (event.key === 'Escape') {
          onCancel();
        }
      }}
    >
      <div>
        <label htmlFor={id} className="text-sm font-medium">
          {t('files.folderName')}
        </label>
        <input
          ref={input}
          id={id}
          className={inputClass}
          value={name}
          maxLength={100}
          onChange={(event) => {
            setName(event.target.value);
          }}
        />
      </div>
      <button type="submit" className={buttonClass} disabled={busy}>
        {t('files.createFolder')}
      </button>
      <button type="button" className={buttonClass} onClick={onCancel}>
        {t('offer.cancel')}
      </button>
    </form>
  );
}

/** Offer folders (CV, recruitment tasks, correspondence, notes, …) with their files. */
export function FilesPanel({ offerId, folders }: { offerId: string; folders: FolderResponse[] }) {
  const { t } = useTranslation();
  const files = useOfferFiles(offerId);
  const upload = useUploadFile(offerId);
  const createFolder = useCreateFolder(offerId);
  const [message, setMessage] = useState('');
  const [chosenId, setChosenId] = useState('');
  const [naming, setNaming] = useState(false);
  const folderSelect = useRef<HTMLSelectElement>(null);
  const selectId = useId();
  const inputId = useId();
  const available = (files.data ?? []).filter((file) => file.status === 'Available');
  const sorted = [...folders].sort((a, b) => a.sortOrder - b.sortOrder);
  const target = sorted.find((folder) => folder.id === chosenId) ?? sorted[0];

  const send = async (folderId: string, list: File[]) => {
    for (const file of list) {
      if (!ALLOWED_EXTENSIONS.includes(extensionOf(file.name))) {
        setMessage(t('files.notAllowed', { name: file.name }));
        continue;
      }

      if (file.size > MAX_FILE_BYTES || file.size === 0) {
        setMessage(t('files.tooLarge', { name: file.name }));
        continue;
      }

      setMessage(t('files.uploading', { name: file.name }));
      try {
        await upload.mutateAsync({ folderId, file });
        setMessage(t('files.uploaded', { name: file.name }));
      } catch {
        setMessage(t('files.failed', { name: file.name }));
      }
    }
  };

  const closeNaming = () => {
    setNaming(false);
    folderSelect.current?.focus();
  };

  return (
    <FoldCard
      store="offers"
      id="files"
      title={t('files.title')}
      note={files.isSuccess ? String(available.length) : undefined}
    >
      <p role="status" className={message ? 'mt-3 rounded-md bg-slate-100 p-2 text-sm' : 'sr-only'}>
        {message}
      </p>
      <div className="mt-4 flex flex-wrap items-end gap-3">
        {target && (
          <>
            <div className="min-w-40">
              <label htmlFor={selectId} className="text-sm font-medium">
                {t('files.folder')}
              </label>
              <select
                ref={folderSelect}
                id={selectId}
                className={inputClass}
                value={target.id}
                onChange={(event) => {
                  setChosenId(event.target.value);
                }}
              >
                {sorted.map((folder) => (
                  <option key={folder.id} value={folder.id}>
                    {folder.name}
                  </option>
                ))}
              </select>
            </div>
            <label
              htmlFor={inputId}
              className={`${buttonClass} relative cursor-pointer focus-within:outline-2 focus-within:outline-blue-600`}
            >
              {t('files.choose')}
              <input
                id={inputId}
                type="file"
                multiple
                className="sr-only"
                aria-label={t('files.chooseIn', { folder: target.name })}
                accept={ALLOWED_EXTENSIONS.map((ext) => `.${ext}`).join(',')}
                onChange={(event) => {
                  void send(target.id, Array.from(event.target.files ?? []));
                  event.target.value = '';
                }}
              />
            </label>
          </>
        )}
        <MoreMenu
          label={t('offer.more')}
          name={t('files.more')}
          entries={[
            {
              key: 'folder',
              label: t('files.newFolder'),
              onSelect: () => {
                setNaming(true);
              },
            },
          ]}
        />
      </div>
      {naming && (
        <NewFolderForm
          busy={createFolder.isPending}
          onCreate={(name) => {
            createFolder.mutate(name, {
              onSuccess: (folder) => {
                // The next files most likely go there.
                setChosenId(folder.id);
                setMessage(t('files.folderCreated', { name: folder.name }));
                closeNaming();
              },
              onError: (error) => {
                setMessage(t(errorKey(error), { defaultValue: t('error.unknown') }));
              },
            });
          }}
          onCancel={closeNaming}
        />
      )}
      <p className="mt-3 text-sm text-slate-600">{t('files.drop')}</p>
      <div className="mt-2 grid gap-2">
        {sorted.map((folder) => (
          <FolderSection
            key={folder.id}
            offerId={offerId}
            folder={folder}
            files={available.filter((file) => file.folderId === folder.id)}
            onDropFiles={(dropped) => void send(folder.id, dropped)}
            onMessage={setMessage}
          />
        ))}
      </div>
    </FoldCard>
  );
}
