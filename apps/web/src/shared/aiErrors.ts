import { useTranslation } from 'react-i18next';
import { ApiError, errorKey } from './api';

/** The message of a failed AI request, with when to try again where the API says so. */
export function useAiError() {
  const { t, i18n } = useTranslation();
  const time = new Intl.DateTimeFormat(i18n.resolvedLanguage, {
    dateStyle: 'medium',
    timeStyle: 'short',
  });

  return (error: unknown) => {
    if (error instanceof ApiError) {
      const details = error.problem as Record<string, unknown>;
      if (error.code === 'ai_quota_exhausted') {
        const at = typeof details.availableAt === 'string' ? new Date(details.availableAt) : null;
        return t(
          details.scope === 'provider'
            ? 'error.ai_quota_exhausted_provider'
            : 'error.ai_quota_exhausted',
          { time: at && !Number.isNaN(at.getTime()) ? time.format(at) : '—' },
        );
      }

      if (error.code === 'github_rate_limited') {
        const at = typeof details.availableAt === 'string' ? new Date(details.availableAt) : null;
        return t('error.github_rate_limited', {
          time: at && !Number.isNaN(at.getTime()) ? time.format(at) : '—',
        });
      }

      if (error.code === 'ai_busy' || error.code === 'rate_limited') {
        const seconds = typeof details.retryAfter === 'number' ? details.retryAfter : 60;
        return t(`error.${error.code}`, { seconds });
      }
    }

    return t(errorKey(error), { defaultValue: t('error.unknown') });
  };
}
