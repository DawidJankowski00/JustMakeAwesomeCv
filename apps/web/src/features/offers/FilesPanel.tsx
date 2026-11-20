import { useCallback, useEffect, useId, useRef, useState, type DragEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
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

function FolderSection({
  offerId,
  folder,
  files,
  onMessage,
}: {
  offerId: string;
  folder: FolderResponse;
  files: FileResponse[];
  onMessage: (message: string) => void;
}) {
  const { t } = useTranslation();
  const upload = useUploadFile(offerId);
  const remove = useDeleteFile(offerId);
  const [dragging, setDragging] = useState(false);
  const [preview, setPreview] = useState<Preview | null>(null);
  const inputId = useId();
  const closePreview = useCallback(() => {
    setPreview((current) => {
      if (current) {
        URL.revokeObjectURL(current.url);
      }

      return null;
    });
  }, []);

  const send = async (list: FileList | File[]) => {
    for (const file of Array.from(list)) {
      if (!ALLOWED_EXTENSIONS.includes(extensionOf(file.name))) {
        onMessage(t('files.notAllowed', { name: file.name }));
        continue;
      }

      if (file.size > MAX_FILE_BYTES || file.size === 0) {
        onMessage(t('files.tooLarge', { name: file.name }));
        continue;
      }

      onMessage(t('files.uploading', { name: file.name }));
      try {
        await upload.mutateAsync({ folderId: folder.id, file });
        onMessage(t('files.uploaded', { name: file.name }));
      } catch {
        onMessage(t('files.failed', { name: file.name }));
      }
    }
  };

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
    void send(event.dataTransfer.files);
  };

  return (
    <section
      aria-label={folder.name}
      className={`rounded-lg border p-3 ${dragging ? 'border-blue-600 bg-blue-50' : 'border-slate-200'}`}
      onDragOver={(event) => {
        event.preventDefault();
        setDragging(true);
      }}
      onDragLeave={() => {
        setDragging(false);
      }}
      onDrop={onDrop}
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="font-medium">{folder.name}</h3>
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
            aria-label={t('files.chooseIn', { folder: folder.name })}
            accept={ALLOWED_EXTENSIONS.map((ext) => `.${ext}`).join(',')}
            onChange={(event) => {
              const list = event.target.files;
              if (list) {
                void send(Array.from(list));
              }

              event.target.value = '';
            }}
          />
        </label>
      </div>
      {files.length === 0 ? (
        <p className="mt-2 text-sm text-slate-500">
          {t('files.empty')} · {t('files.drop')}
        </p>
      ) : (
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

/** Offer folders (CV, recruitment tasks, correspondence, notes, …) with their files. */
export function FilesPanel({ offerId, folders }: { offerId: string; folders: FolderResponse[] }) {
  const { t } = useTranslation();
  const files = useOfferFiles(offerId);
  const createFolder = useCreateFolder(offerId);
  const [message, setMessage] = useState('');
  const [folderName, setFolderName] = useState('');
  const folderInput = useId();
  const available = (files.data ?? []).filter((file) => file.status === 'Available');
  const sorted = [...folders].sort((a, b) => a.sortOrder - b.sortOrder);

  return (
    <section
      aria-labelledby="files-title"
      className="rounded-xl border border-slate-200 bg-white p-6"
    >
      <h2 id="files-title" className="text-xl font-semibold">
        {t('files.title')}
      </h2>
      <p role="status" className={message ? 'mt-3 rounded-md bg-slate-100 p-2 text-sm' : 'sr-only'}>
        {message}
      </p>
      <div className="mt-4 grid gap-3">
        {sorted.map((folder) => (
          <FolderSection
            key={folder.id}
            offerId={offerId}
            folder={folder}
            files={available.filter((file) => file.folderId === folder.id)}
            onMessage={setMessage}
          />
        ))}
      </div>
      <form
        className="mt-4 flex flex-wrap items-end gap-3"
        onSubmit={(event) => {
          event.preventDefault();
          const name = folderName.trim();
          if (name) {
            createFolder.mutate(name, {
              onSuccess: () => {
                setFolderName('');
              },
              onError: (error) => {
                setMessage(t(errorKey(error), { defaultValue: t('error.unknown') }));
              },
            });
          }
        }}
      >
        <div>
          <label htmlFor={folderInput} className="text-sm font-medium">
            {t('files.folderName')}
          </label>
          <input
            id={folderInput}
            className={inputClass}
            value={folderName}
            maxLength={100}
            onChange={(event) => {
              setFolderName(event.target.value);
            }}
          />
        </div>
        <button type="submit" className={buttonClass} disabled={createFolder.isPending}>
          {t('files.newFolder')}
        </button>
      </form>
    </section>
  );
}
