import { useQueryClient } from '@tanstack/react-query';
import { useCallback, useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import type { StepControl } from './components/UndoRedoButtons';
import { useCloudEditor, type StepDirection } from './cloudStore';
import { savedChangeAuthorKey, useSavedChange, type SavedChange } from './savedSteps';
import { markStep, usePlaces } from './stepLabels';
import type { Step } from './steps';
import { useEditorStore } from './store';

export interface StepControls {
  undo: StepControl;
  redo: StepControl;
}

/** What the next unsaved step changes; "CV name" when it is only the name. */
function useStepPlaces(step: Step | undefined, direction: StepDirection): string {
  const { t } = useTranslation();
  const cv = useEditorStore((s) => s.cv);
  const other = step?.cv ?? null;
  const places = usePlaces(direction === 'undo' ? other : cv, direction === 'undo' ? cv : other);
  return places || (step?.name == null ? '' : t('cloud.name'));
}

/** Undo and Redo of the guest CV: the steps of the form only. */
export function useGuestSteps(): StepControls {
  const undoStep = useEditorStore((s) => s.past.at(-1));
  const redoStep = useEditorStore((s) => s.future[0]);
  const undoWhat = useStepPlaces(undoStep, 'undo');
  const redoWhat = useStepPlaces(redoStep, 'redo');
  const run = (direction: StepDirection) => () => {
    const editor = useEditorStore.getState();
    const before = editor.cv;
    if (direction === 'undo' ? editor.undoStep() : editor.redoStep()) {
      markStep(before, useEditorStore.getState().cv);
    }
  };

  return {
    undo: { enabled: undoStep !== undefined, what: undoWhat, run: run('undo') },
    redo: { enabled: redoStep !== undefined, what: redoWhat, run: run('redo') },
  };
}

/**
 * Undo and Redo of a CV of the account: unsaved edits first, then the saved changes, the
 * assistant's included. `checkElsewhere` loads a newer version made elsewhere.
 */
export function useCloudSteps(cvId: string, checkElsewhere: () => Promise<unknown>): StepControls {
  const { t } = useTranslation();
  const client = useQueryClient();
  const ready = useCloudEditor((s) => s.cvId === cvId && s.phase === 'ready');
  const saved = useCloudEditor((s) => s.saved);
  const dirty = useCloudEditor((s) => s.dirty);
  const conflict = useCloudEditor((s) => s.conflict);
  const cv = useEditorStore((s) => s.cv);
  const undoStep = useEditorStore((s) => s.past.at(-1));
  const redoStep = useEditorStore((s) => (s.savedUndone > 0 ? undefined : s.future[0]));

  const free = ready && !conflict;
  // Edits restored from the draft have no steps of their own: they are undone all at once.
  const undoDraft = free && !undoStep && dirty;
  const undoSaved = free && !undoStep && !dirty && saved.canUndo === true;
  const redoSaved = free && !redoStep && !dirty && saved.canRedo === true;

  const undoChange = useSavedChange(cvId, saved.versionNo, 'undo', undoSaved);
  const redoChange = useSavedChange(cvId, saved.versionNo, 'redo', redoSaved);
  const undoPlaces = useStepPlaces(undoStep, 'undo');
  const redoPlaces = useStepPlaces(redoStep, 'redo');
  const draftPlaces = usePlaces(undoDraft ? saved.cv : null, cv);
  const undoSavedPlaces = usePlaces(undoChange?.before ?? null, undoChange?.after ?? null);
  const redoSavedPlaces = usePlaces(redoChange?.before ?? null, redoChange?.after ?? null);

  const byYou = (place: string) =>
    place && t('steps.by', { place, author: t('changes.author.user') });
  const bySaved = (place: string, change: SavedChange | undefined) =>
    change
      ? t('steps.by', {
          place: place || t('steps.savedChange'),
          author: t(savedChangeAuthorKey(change.author)),
        })
      : '';
  const undoWhat = undoSaved
    ? bySaved(undoSavedPlaces, undoChange)
    : byYou(undoStep ? undoPlaces : draftPlaces);
  const redoWhat = redoSaved ? bySaved(redoSavedPlaces, redoChange) : byYou(redoPlaces);

  const run = async (direction: StepDirection, what: string) => {
    const result = await useCloudEditor.getState().step(direction);
    const { showToast } = useEditorStore.getState();
    switch (result.outcome) {
      case 'edit':
        markStep(result.before, result.after);
        break;
      case 'saved':
        void client.invalidateQueries({ queryKey: ['cvs'] });
        markStep(result.before, result.after);
        showToast(t(`steps.${direction}Done`, { what: what || t('steps.savedChange') }));
        break;
      case 'changed':
        // Nothing was undone: the user sees the newer change first and decides again.
        await checkElsewhere();
        showToast(t('steps.changedElsewhere'));
        break;
      case 'error':
        showToast(t(errorKey(result.error), { defaultValue: t('error.unknown') }));
        break;
      case 'skipped':
        break;
    }
  };

  return {
    undo: {
      enabled: free && (undoStep !== undefined || undoDraft || undoSaved),
      what: undoWhat,
      run: () => void run('undo', undoWhat),
    },
    redo: {
      enabled: free && (redoStep !== undefined || redoSaved),
      what: redoWhat,
      run: () => void run('redo', redoWhat),
    },
  };
}

/**
 * Ctrl+Z and Ctrl+Y (or Ctrl+Shift+Z), also in the form's text fields: the browser's own undo would
 * change a field without the steps knowing. An open dialog keeps the browser's undo for its fields.
 */
export function useStepShortcuts({ undo, redo }: StepControls): void {
  const onKey = useCallback(
    (event: KeyboardEvent) => {
      if (!(event.ctrlKey || event.metaKey) || event.altKey) {
        return;
      }

      const key = event.key.toLowerCase();
      const control =
        key === 'z' ? (event.shiftKey ? redo : undo) : key === 'y' && !event.shiftKey ? redo : null;
      if (!control || document.querySelector('[aria-modal="true"]')) {
        return;
      }

      event.preventDefault();
      if (control.enabled) {
        control.run();
      }
    },
    [undo, redo],
  );

  useEffect(() => {
    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
    };
  }, [onKey]);
}
