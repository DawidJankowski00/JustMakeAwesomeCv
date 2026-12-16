import { useQuery } from '@tanstack/react-query';
import { api, unwrap } from '../../shared/api';

/** How many of the last changed offers and CVs the home page shows. */
export const RECENT = 5;

/** The last changed offers. Every change of an offer refreshes this key (invalidateOffers in features/offers). */
export function useRecentOffers() {
  return useQuery({
    queryKey: ['offers', 'recent'],
    queryFn: async () => {
      const page = await unwrap(
        api.GET('/api/v1/offers', { params: { query: { sort: 'updated', limit: RECENT } } }),
      );
      return page.items;
    },
  });
}

/** The last changed CVs; the same list (and key) as My CVs, which puts the main ones first. */
export function useRecentCvs() {
  return useQuery({
    queryKey: ['cvs'],
    queryFn: () => unwrap(api.GET('/api/v1/cvs')),
    select: (cvs) =>
      [...cvs].sort((a, b) => Date.parse(b.updatedAt) - Date.parse(a.updatedAt)).slice(0, RECENT),
  });
}

export function useStages() {
  return useQuery({
    queryKey: ['stages'],
    staleTime: Infinity,
    queryFn: () => unwrap(api.GET('/api/v1/stages')),
  });
}
