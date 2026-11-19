import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, newIdempotencyKey, unwrap } from '../../shared/api';
import { offerKeys, type FileResponse } from './api';

/** Same limits as the API (FileRules): checked before uploading, so mistakes are reported at once. */
export const MAX_FILE_BYTES = 25 * 1024 * 1024;
export const ALLOWED_EXTENSIONS = ['pdf', 'docx', 'zip', 'png', 'jpg', 'jpeg', 'txt', 'md', 'eml'];

export const extensionOf = (name: string) => name.split('.').pop()?.toLowerCase() ?? '';

/** Files the browser can show inline (in a frame or as an image). */
export const canPreview = (file: Pick<FileResponse, 'contentType'>) =>
  file.contentType === 'application/pdf' || file.contentType.startsWith('image/');

export function useOfferFiles(offerId: string) {
  return useQuery({
    queryKey: offerKeys.files(offerId),
    queryFn: () =>
      unwrap(api.GET('/api/v1/offers/{offerId}/files', { params: { path: { offerId } } })),
  });
}

async function sha256Hex(file: Blob): Promise<string> {
  const digest = await crypto.subtle.digest('SHA-256', await file.arrayBuffer());
  return Array.from(new Uint8Array(digest), (b) => b.toString(16).padStart(2, '0')).join('');
}

export class UploadError extends Error {
  constructor(readonly status: number) {
    super(`Upload to storage failed with status ${String(status)}.`);
    this.name = 'UploadError';
  }
}

/**
 * Uploads a file the way the API expects: register it (a 5-minute signed URL), send the bytes straight
 * to Blob Storage, then confirm, which checks the size and the file signature.
 */
export async function uploadFile(
  offerId: string,
  folderId: string,
  file: File,
): Promise<FileResponse> {
  const ticket = await unwrap(
    api.POST('/api/v1/offers/{offerId}/files/upload-url', {
      params: { path: { offerId } },
      body: {
        folderId,
        fileName: file.name,
        sizeBytes: file.size,
        sha256: await sha256Hex(file),
        source: 'Web',
      },
      headers: { 'Idempotency-Key': newIdempotencyKey() },
    }),
  );
  const response = await fetch(ticket.uploadUrl, {
    method: 'PUT',
    headers: ticket.requiredHeaders,
    body: file,
  });
  if (!response.ok) {
    throw new UploadError(response.status);
  }

  return unwrap(
    api.POST('/api/v1/files/{id}/confirm', { params: { path: { id: ticket.fileId } } }),
  );
}

export function useUploadFile(offerId: string) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ folderId, file }: { folderId: string; file: File }) =>
      uploadFile(offerId, folderId, file),
    onSettled: () => client.invalidateQueries({ queryKey: offerKeys.files(offerId) }),
  });
}

/** A short-lived signed link to the file. */
export function downloadUrl(fileId: string) {
  return unwrap(api.GET('/api/v1/files/{id}/download-url', { params: { path: { id: fileId } } }));
}

export function useDeleteFile(offerId: string) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (fileId: string) =>
      unwrap(
        api.DELETE('/api/v1/files/{id}', {
          params: { path: { id: fileId } },
          headers: { 'Idempotency-Key': newIdempotencyKey() },
        }),
      ),
    onSettled: () => client.invalidateQueries({ queryKey: offerKeys.files(offerId) }),
  });
}

export function useCreateFolder(offerId: string) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (name: string) =>
      unwrap(
        api.POST('/api/v1/offers/{offerId}/folders', {
          params: { path: { offerId } },
          body: { name, parentId: null },
          headers: { 'Idempotency-Key': newIdempotencyKey() },
        }),
      ),
    onSettled: () => client.invalidateQueries({ queryKey: offerKeys.detail(offerId) }),
  });
}
