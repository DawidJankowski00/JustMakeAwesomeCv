import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError } from '../../shared/api';
import {
  chooseLocalAiModel,
  getLocalAiModels,
  modelsQueryKey,
  type AiFeature,
  type LocalAiModel,
  type LocalAiModels,
} from './localAiApi';

function modelLabel(model: LocalAiModel): string {
  return model.displayName === model.id ? model.id : `${model.displayName} (${model.id})`;
}

/** The Gemini model of each AI feature: the default unless the user picks a model Gemini lists for the key. */
export function GeminiModels() {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [message, setMessage] = useState<string | null>(null);

  const query = useQuery<LocalAiModels>({ queryKey: modelsQueryKey, queryFn: getLocalAiModels });

  const choose = useMutation({
    mutationFn: ({ feature, model }: { feature: AiFeature; model: string | null }) =>
      chooseLocalAiModel(feature, model),
    onSuccess: (models, { feature, model }) => {
      queryClient.setQueryData(modelsQueryKey, models);
      const chosen = models.available.find((available) => available.id === model);
      const defaultModel = models.features.find((f) => f.feature === feature)?.defaultModel ?? '';
      setMessage(
        t('settings.ai.models.saved', {
          feature: t(`settings.ai.models.feature.${feature}`),
          model: chosen
            ? modelLabel(chosen)
            : t('settings.ai.models.default', { model: defaultModel }),
        }),
      );
    },
    onError: (error) => {
      setMessage(
        error instanceof ApiError && error.code === 'unknown_ai_model'
          ? t('settings.ai.models.unknown')
          : t('settings.ai.models.notListed'),
      );
      void queryClient.invalidateQueries({ queryKey: modelsQueryKey });
    },
  });

  if (!query.isSuccess) {
    return null;
  }

  const models = query.data;
  const listStatus =
    models.status === 'ok'
      ? null
      : models.status === 'not_configured'
        ? t('settings.ai.models.needKey')
        : t('settings.ai.models.listFailed', { reason: t(`settings.ai.test.${models.status}`) });
  const hasChosen = models.features.some((feature) => feature.chosenModel !== null);

  return (
    <section
      aria-labelledby="ai-models-heading"
      className="space-y-3 border-t border-slate-200 pt-4"
    >
      <h3 id="ai-models-heading" className="text-base font-semibold text-slate-900">
        {t('settings.ai.models.title')}
      </h3>
      <p className="text-xs text-slate-500">{t('settings.ai.models.hint')}</p>
      {models.features.map((feature) => {
        const id = `ai-model-${feature.feature}`;
        const chosenMissing =
          feature.chosenModel !== null &&
          !models.available.some((available) => available.id === feature.chosenModel);
        return (
          <div key={feature.feature}>
            <label htmlFor={id} className="block text-sm font-medium text-slate-700">
              {t(`settings.ai.models.feature.${feature.feature}`)}
            </label>
            <select
              id={id}
              value={feature.chosenModel ?? ''}
              disabled={choose.isPending}
              onChange={(event) => {
                choose.mutate({ feature: feature.feature, model: event.target.value || null });
              }}
              className="mt-1 w-full rounded-md border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 focus:border-blue-600 focus:outline-none"
            >
              <option value="">
                {t('settings.ai.models.default', { model: feature.defaultModel })}
              </option>
              {models.available.map((model) => (
                <option key={model.id} value={model.id}>
                  {modelLabel(model)}
                </option>
              ))}
              {chosenMissing && feature.chosenModel && (
                <option value={feature.chosenModel}>{feature.chosenModel}</option>
              )}
            </select>
          </div>
        );
      })}
      <button
        type="button"
        disabled={query.isFetching || choose.isPending}
        onClick={() => {
          setMessage(null);
          void query.refetch();
        }}
        className="rounded-md border border-slate-300 bg-white px-4 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-50"
      >
        {t('settings.ai.models.refresh')}
      </button>
      {(message ?? listStatus) && (
        <p role="status" aria-live="polite" className="text-sm text-slate-600">
          {message ?? listStatus}
        </p>
      )}
      {hasChosen && <p className="text-xs text-slate-500">{t('settings.ai.models.note')}</p>}
    </section>
  );
}
