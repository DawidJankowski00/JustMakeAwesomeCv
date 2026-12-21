import { toDocument, type CvState } from '@jmac/cv-engine';
import { useMemo } from 'react';
import { useTranslation } from 'react-i18next';
import { diffCvVersions, type CvChange } from '../../shared/cvDiff';
import { isRemovedListEntry, showCvFields } from './fieldTarget';

type Content = Record<string, unknown>;

const asContent = (cv: CvState) => toDocument(cv) as unknown as Content;

/** "Summary", or "Summary +2" when a step changed more places. */
function placesOf(changes: CvChange[]): string {
  const places = [...new Set(changes.map((change) => change.placeLabel))];
  return places.length > 1 ? `${places[0] ?? ''} +${String(places.length - 1)}` : (places[0] ?? '');
}

/** The places that differ between two states, for a button; empty when one of them is not there. */
export function usePlaces(before: CvState | null, after: CvState | null) {
  const { i18n } = useTranslation();
  const language = i18n.language;
  return useMemo(() => {
    if (!before || !after) {
      return '';
    }

    const translate = i18n.getFixedT(language);
    return placesOf(
      diffCvVersions(asContent(before), asContent(after), (key, vars) =>
        vars ? translate(key, vars) : translate(key),
      ),
    );
  }, [before, after, i18n, language]);
}

/** Marks in the form what a step changed, once React has shown it. */
export function markStep(before: CvState, after: CvState): void {
  const changes = diffCvVersions(asContent(before), asContent(after));
  window.requestAnimationFrame(() => {
    showCvFields(
      changes
        .filter((change) => !isRemovedListEntry(change.kind, change.path))
        .map((change) => change.path),
    );
  });
}
