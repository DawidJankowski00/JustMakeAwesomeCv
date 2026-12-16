import { useBlocker } from '@tanstack/react-router';
import { useTranslation } from 'react-i18next';

const sectionOf = (search: object) => ('section' in search ? search.section : undefined);

/**
 * Asks before a form with unsaved changes is left: for another page or section of My skills, and (the
 * browser's own question) before the tab is closed. Returns the question for the form's Cancel.
 */
export function useLeaveGuard(dirty: boolean): () => boolean {
  const { t } = useTranslation();
  const agreed = () => !dirty || window.confirm(t('profile.confirmDiscard'));

  useBlocker({
    // A closed form only leaves `open` in the address: that is no way out of the section.
    shouldBlockFn: ({ current, next }) =>
      (current.pathname !== next.pathname ||
        sectionOf(current.search) !== sectionOf(next.search)) &&
      !agreed(),
    enableBeforeUnload: () => dirty,
  });

  return agreed;
}
