import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type SyntheticEvent } from 'react';
import { useTranslation } from 'react-i18next';
import { api, errorKey, unwrap } from '../../shared/api';
import { GeminiModels } from './GeminiModels';
import {
  getLocalAiSettings,
  modelsQueryKey,
  testLocalAiKey,
  updateLocalAiKey,
  type LocalAiSettings,
} from './localAiApi';

const settingsQueryKey = ['local-ai-settings'] as const;
const proposalSettingsQueryKey = ['profile', 'proposals', 'settings'] as const;

export function SettingsPage() {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [apiKeyInput, setApiKeyInput] = useState('');
  const [statusMessage, setStatusMessage] = useState<string | null>(null);
  const [statusTone, setStatusTone] = useState<'neutral' | 'ok' | 'error'>('neutral');

  const query = useQuery<LocalAiSettings>({
    queryKey: settingsQueryKey,
    queryFn: getLocalAiSettings,
  });

  const proposalSettings = useQuery({
    queryKey: proposalSettingsQueryKey,
    queryFn: () => unwrap(api.GET('/api/v1/profile/proposals/settings')),
  });

  const [proposalStatus, setProposalStatus] = useState<string | null>(null);
  const [gitHubAccountInput, setGitHubAccountInput] = useState<string | null>(null);
  const effectiveGitHubAccount = gitHubAccountInput ?? proposalSettings.data?.gitHubAccount ?? '';

  const updateProposalSettings = useMutation({
    mutationFn: (payload: { autoSaveNew: boolean; gitHubAccount: string | null }) =>
      unwrap(api.PUT('/api/v1/profile/proposals/settings', { body: payload })),
    onSuccess: (updated) => {
      queryClient.setQueryData(proposalSettingsQueryKey, updated);
      setGitHubAccountInput(null);
      setProposalStatus(
        updated.autoSaveNew
          ? t('settings.proposals.autoSaveOn')
          : t('settings.proposals.autoSaveOff'),
      );
    },
    onError: (error) => {
      setProposalStatus(t(errorKey(error), { defaultValue: t('error.network') }));
    },
  });

  const saveMutation = useMutation({
    mutationFn: (nextKey: string | null) => updateLocalAiKey(nextKey),
    onSuccess: (updated, nextKey) => {
      queryClient.setQueryData(settingsQueryKey, updated);
      void queryClient.invalidateQueries({ queryKey: modelsQueryKey });
      setApiKeyInput('');
      setStatusTone('ok');
      setStatusMessage(nextKey === null ? t('settings.ai.removed') : t('settings.ai.saved'));
    },
    onError: (error) => {
      setStatusTone('error');
      setStatusMessage(t(errorKey(error), { defaultValue: t('error.network') }));
    },
  });

  const testMutation = useMutation({
    mutationFn: (candidate: string | null) => testLocalAiKey(candidate),
    onSuccess: (result) => {
      setStatusTone(result.ok ? 'ok' : 'error');
      setStatusMessage(t(`settings.ai.test.${result.status}`));
    },
    onError: (error) => {
      setStatusTone('error');
      setStatusMessage(t(errorKey(error), { defaultValue: t('error.network') }));
    },
  });

  const busy = saveMutation.isPending || testMutation.isPending;

  const handleSave = (event: SyntheticEvent) => {
    event.preventDefault();
    const trimmed = apiKeyInput.trim();
    if (!trimmed) {
      return;
    }
    saveMutation.mutate(trimmed);
  };

  const handleTest = () => {
    const trimmed = apiKeyInput.trim();
    testMutation.mutate(trimmed ? trimmed : null);
  };

  const handleRemove = () => {
    saveMutation.mutate(null);
  };

  return (
    <div className="mx-auto max-w-2xl space-y-6">
      <h1 className="text-2xl font-semibold text-slate-900">{t('settings.title')}</h1>

      <section
        aria-labelledby="ai-settings-heading"
        className="rounded-lg border border-slate-200 bg-white p-6 shadow-xs"
      >
        <h2 id="ai-settings-heading" className="text-lg font-semibold text-slate-900">
          {t('settings.ai.title')}
        </h2>

        {query.isPending && <p className="mt-3 text-sm text-slate-600">{t('cvs.loading')}</p>}

        {query.isError && (
          <p className="mt-3 text-sm text-red-700" role="alert">
            {t(errorKey(query.error), { defaultValue: t('error.network') })}
          </p>
        )}

        {query.isSuccess && !query.data.available && (
          <p className="mt-3 text-sm text-slate-600">{t('settings.ai.notLocal')}</p>
        )}

        {query.isSuccess && query.data.available && (
          <div className="mt-4 space-y-4">
            <p className="text-sm text-slate-700">
              {query.data.configured ? t('settings.ai.statusSet') : t('settings.ai.statusNotSet')}
            </p>
            <p className="text-xs text-slate-500">
              {t('settings.ai.quota', { limit: query.data.dailyRequestQuota })}
            </p>

            <form onSubmit={handleSave} className="space-y-3">
              <div>
                <label
                  htmlFor="gemini-api-key"
                  className="block text-sm font-medium text-slate-700"
                >
                  {t('settings.ai.keyLabel')}
                </label>
                <input
                  id="gemini-api-key"
                  type="password"
                  autoComplete="off"
                  spellCheck={false}
                  value={apiKeyInput}
                  onChange={(event) => {
                    setApiKeyInput(event.target.value);
                  }}
                  placeholder={t('settings.ai.keyPlaceholder')}
                  className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm text-slate-900 focus:border-blue-600 focus:outline-none"
                />
              </div>

              <div className="flex flex-wrap gap-2">
                <button
                  type="submit"
                  disabled={busy || apiKeyInput.trim().length === 0}
                  className="rounded-md bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-700 disabled:opacity-50"
                >
                  {t('settings.ai.save')}
                </button>
                <button
                  type="button"
                  disabled={busy}
                  onClick={handleTest}
                  className="rounded-md border border-slate-300 bg-white px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-50"
                >
                  {t('settings.ai.test')}
                </button>
                {query.data.configured && (
                  <button
                    type="button"
                    disabled={busy}
                    onClick={handleRemove}
                    className="rounded-md border border-red-300 bg-white px-4 py-2 text-sm font-medium text-red-700 hover:bg-red-50 disabled:opacity-50"
                  >
                    {t('settings.ai.remove')}
                  </button>
                )}
              </div>
            </form>

            {statusMessage && (
              <p
                role="status"
                aria-live="polite"
                className={
                  statusTone === 'error'
                    ? 'text-sm text-red-700'
                    : statusTone === 'ok'
                      ? 'text-sm text-emerald-700'
                      : 'text-sm text-slate-600'
                }
              >
                {statusMessage}
              </p>
            )}

            <GeminiModels />
          </div>
        )}
      </section>

      <section
        aria-labelledby="proposals-settings-heading"
        className="rounded-lg border border-slate-200 bg-white p-6 shadow-xs"
      >
        <h2 id="proposals-settings-heading" className="text-lg font-semibold text-slate-900">
          {t('settings.proposals.title')}
        </h2>
        <p className="mt-1 text-sm text-slate-600">{t('settings.proposals.hint')}</p>

        {proposalSettings.isPending && (
          <p className="mt-3 text-sm text-slate-600">{t('cvs.loading')}</p>
        )}

        {proposalSettings.isSuccess && (
          <div className="mt-4 space-y-3">
            <label className="flex items-start gap-2.5 text-sm text-slate-800">
              <input
                type="checkbox"
                checked={proposalSettings.data.autoSaveNew}
                disabled={updateProposalSettings.isPending}
                onChange={(event) => {
                  updateProposalSettings.mutate({
                    autoSaveNew: event.target.checked,
                    gitHubAccount: effectiveGitHubAccount.trim() || null,
                  });
                }}
                className="mt-0.5 h-4 w-4 rounded border-slate-300 text-blue-600 focus:ring-blue-600"
              />
              <span>{t('settings.proposals.autoSaveLabel')}</span>
            </label>
            <form
              onSubmit={(event) => {
                event.preventDefault();
                updateProposalSettings.mutate({
                  autoSaveNew: proposalSettings.data.autoSaveNew,
                  gitHubAccount: effectiveGitHubAccount.trim() || null,
                });
              }}
              className="flex flex-wrap items-end gap-2"
            >
              <div className="min-w-48 flex-1">
                <label
                  htmlFor="proposal-github-account"
                  className="block text-sm font-medium text-slate-700"
                >
                  {t('settings.proposals.githubAccountLabel')}
                </label>
                <input
                  id="proposal-github-account"
                  type="text"
                  maxLength={40}
                  spellCheck={false}
                  placeholder="octocat"
                  value={effectiveGitHubAccount}
                  onChange={(event) => {
                    setGitHubAccountInput(event.target.value);
                  }}
                  className="mt-1 w-full rounded-md border border-slate-300 px-3 py-2 text-sm text-slate-900 focus:border-blue-600 focus:outline-none"
                />
              </div>
              <button
                type="submit"
                disabled={updateProposalSettings.isPending}
                className="rounded-md border border-slate-300 bg-white px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-50"
              >
                {t('settings.proposals.saveAccount')}
              </button>
            </form>
            {proposalStatus && (
              <p role="status" aria-live="polite" className="text-sm text-slate-600">
                {proposalStatus}
              </p>
            )}
          </div>
        )}
      </section>
    </div>
  );
}
