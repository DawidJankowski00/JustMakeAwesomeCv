import { useQueryClient } from '@tanstack/react-query';
import { useRouterState } from '@tanstack/react-router';
import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { buttonClass } from '../ui/styles';
import { isSafeToRefresh, pageLeft, refreshPage, useAppVersion, watchVersion } from './appVersion';

/** Refreshes for the user; asks first when that would lose something, also when it was typed while preparing. */
async function refreshAsked(question: string): Promise<void> {
  if ((await isSafeToRefresh()) && (await refreshPage())) {
    return;
  }

  if (window.confirm(question)) {
    await refreshPage({ mayLose: true });
  }
}

/** Says under the main menu that the app was updated, or that it does not answer. Shows nothing otherwise. */
export function VersionBar() {
  const { t } = useTranslation();
  const client = useQueryClient();
  const pathname = useRouterState({ select: (s) => s.location.pathname });
  const ready = useAppVersion((s) => s.ready !== null);
  const refreshing = useAppVersion((s) => s.refreshing);
  const unreachable = useAppVersion((s) => s.unreachable);
  const reconnects = useAppVersion((s) => s.reconnects);

  useEffect(() => watchVersion({ isBusy: () => client.isMutating() > 0 }), [client]);

  useEffect(() => pageLeft, [pathname]);

  // What failed while the app was away is asked for again.
  useEffect(() => {
    if (reconnects > 0) {
      void client.refetchQueries({ type: 'active', predicate: (q) => q.state.status === 'error' });
    }
  }, [client, reconnects]);

  if (!ready && !unreachable) {
    return null;
  }

  return (
    <section
      data-version-bar
      aria-label={t('version.bar')}
      className="flex flex-wrap items-center gap-x-4 gap-y-2 border-b border-amber-300 bg-amber-50 px-4 py-2 text-sm text-amber-950 print:hidden"
    >
      <p role="status">{t(unreachable ? 'version.unreachable' : 'version.ready')}</p>
      {ready && !unreachable && (
        <button
          type="button"
          className={buttonClass}
          disabled={refreshing}
          onClick={() => {
            void refreshAsked(t('version.unsaved'));
          }}
        >
          {t(refreshing ? 'version.refreshing' : 'version.refresh')}
        </button>
      )}
    </section>
  );
}
