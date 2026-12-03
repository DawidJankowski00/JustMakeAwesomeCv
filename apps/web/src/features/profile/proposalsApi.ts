import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, unwrap, type Schemas } from '../../shared/api';
import { profileKeys } from './api';

export type ProfileProposal = Schemas['ProfileProposalResponse'];
export type ProposalsInbox = Schemas['ProposalsInboxResponse'];
export type ProposalSettings = Schemas['ProposalSettingsResponse'];
export type ApproveProposalRequest = Schemas['ApproveProposalRequest'];

export const proposalKeys = {
  inbox: ['profile', 'proposals'] as const,
  settings: ['profile', 'proposals', 'settings'] as const,
};

export function useProposalsInbox() {
  return useQuery({
    queryKey: proposalKeys.inbox,
    queryFn: () => unwrap(api.GET('/api/v1/profile/proposals')),
  });
}

export function useApproveProposal() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({ id, edit }: { id: string; edit?: ApproveProposalRequest }) =>
      unwrap(
        api.POST('/api/v1/profile/proposals/{id}/approve', {
          params: { path: { id } },
          body: edit ?? {},
        }),
      ),
    onSuccess: async () => {
      await Promise.all([
        client.invalidateQueries({ queryKey: proposalKeys.inbox }),
        client.invalidateQueries({ queryKey: profileKeys.all }),
      ]);
    },
  });
}

export function useMergeProposal() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (id: string) =>
      unwrap(
        api.POST('/api/v1/profile/proposals/{id}/merge', {
          params: { path: { id } },
        }),
      ),
    onSuccess: async () => {
      await Promise.all([
        client.invalidateQueries({ queryKey: proposalKeys.inbox }),
        client.invalidateQueries({ queryKey: profileKeys.all }),
      ]);
    },
  });
}

export function useDropProposal() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (id: string) =>
      unwrap(
        api.POST('/api/v1/profile/proposals/{id}/drop', {
          params: { path: { id } },
        }),
      ),
    onSuccess: async () => {
      await client.invalidateQueries({ queryKey: proposalKeys.inbox });
    },
  });
}

export function useApproveAllNewProposals() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: () => unwrap(api.POST('/api/v1/profile/proposals/approve-new')),
    onSuccess: async () => {
      await Promise.all([
        client.invalidateQueries({ queryKey: proposalKeys.inbox }),
        client.invalidateQueries({ queryKey: profileKeys.all }),
      ]);
    },
  });
}

export type ProposeFromDocumentResult = Schemas['ProposeFromDocumentResponse'];

/** The largest PDF the API reads (bytes). */
export const MAX_PDF_BYTES = 5 * 1024 * 1024;

/**
 * A CV or LinkedIn PDF the user chose: the API reads its text layer (no OCR), the server's AI lists the entries
 * with their quotes, and only what is written in the file becomes proposals.
 */
export function useProposeFromPdf() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: async (file: File): Promise<ProposeFromDocumentResult> => {
      const { text } = await unwrap(
        api.POST('/api/v1/profile/proposals/document-text', {
          body: file as unknown as Schemas['Stream'],
          bodySerializer: (body: unknown) => body as BodyInit,
          headers: { 'Content-Type': 'application/pdf' },
        }),
      );
      return unwrap(
        api.POST('/api/v1/profile/proposals/from-document', { body: { source: file.name, text } }),
      );
    },
    onSuccess: async () => {
      await Promise.all([
        client.invalidateQueries({ queryKey: proposalKeys.inbox }),
        client.invalidateQueries({ queryKey: profileKeys.all }),
      ]);
    },
  });
}
