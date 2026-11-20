import type { Schemas } from '@jmac/api-client';
import type { SavedOffer } from '../shared/messages';

export const toSaved = (offer: Schemas['OfferSummary'] | Schemas['OfferDetails']): SavedOffer => ({
  id: offer.id,
  title: offer.title,
  company: offer.company,
  stage: offer.stage,
  appliedAt: offer.appliedAt,
});
