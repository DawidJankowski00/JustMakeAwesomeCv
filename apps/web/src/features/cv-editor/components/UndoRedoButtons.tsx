import { useTranslation } from 'react-i18next';

/** One direction of the toolbar's Undo and Redo. */
export interface StepControl {
  enabled: boolean;
  /** What will be undone or made again, e.g. "Summary (Assistant)"; empty while it is not known. */
  what: string;
  run: () => void;
}

/** The buttons keep the focus when there is nothing more to undo, so the keyboard stays in place. */
export function UndoRedoButtons({ undo, redo }: { undo: StepControl; redo: StepControl }) {
  const { t } = useTranslation();
  return (
    <div className="step-buttons" role="group" aria-label={t('steps.group')}>
      {(
        [
          ['undo', undo, '↶', 'Ctrl+Z'],
          ['redo', redo, '↷', 'Ctrl+Y'],
        ] as const
      ).map(([kind, control, icon, keys]) => {
        const what =
          control.enabled && control.what
            ? t(`steps.${kind}What`, { what: control.what })
            : t(`steps.${kind}`);
        return (
          <button
            key={kind}
            type="button"
            className="btn ghost"
            // The name stays the same; what is next is the description, also for screen readers.
            aria-label={t(`steps.${kind}`)}
            title={`${what} (${keys})`}
            aria-disabled={!control.enabled}
            onClick={() => {
              if (control.enabled) {
                control.run();
              }
            }}
          >
            <span aria-hidden="true">{icon}</span>
          </button>
        );
      })}
    </div>
  );
}
