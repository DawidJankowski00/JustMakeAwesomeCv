import type { CvState } from '@jmac/cv-engine';
import { mergeCvVersions } from './mergeCv';

/** Edits of the same field closer together than this are one step. */
export const stepTiming = { groupMs: 2_000 };

/** The most steps kept in memory; the oldest are dropped. */
const MAX_STEPS = 100;

/** The form as it was at one moment. The name is only there when the step changed it. */
export interface Step {
  id: number;
  cv: CvState;
  name: string | null;
  /** The field that was typed in; null when the next edit must not join this step. */
  field: string | null;
  at: number;
}

/** What Undo and Redo of unsaved edits go through; kept in memory only. */
export interface Steps {
  /** States before each edit, the newest last. */
  past: Step[];
  /** States that were left by Undo, the next one first. */
  future: Step[];
  /**
   * How many saved changes were taken back after `future` was left: Redo makes those again first,
   * because `future` was made on top of them.
   */
  savedUndone: number;
}

export const noSteps: Steps = { past: [], future: [], savedUndone: 0 };

let lastId = 0;

const newStep = (cv: CvState, name: string | null, field: string | null): Step => ({
  id: ++lastId,
  cv,
  name,
  field,
  at: Date.now(),
});

/** Ends the current step: the next edit starts a new one, also in the same field. */
export function sealSteps(past: Step[]): Step[] {
  const last = past.at(-1);
  return last?.field == null ? past : [...past.slice(0, -1), { ...last, field: null }];
}

/** Remembers the state before an edit. A new edit ends Redo. */
export function recordStep(
  { past }: Steps,
  before: CvState,
  field: string | null,
  name: string | null = null,
): Steps {
  const last = past.at(-1);
  const now = Date.now();
  const joined = field !== null && last?.field === field && now - last.at < stepTiming.groupMs;
  return {
    past: joined
      ? [...past.slice(0, -1), { ...last, at: now }]
      : [...past, newStep(before, name, field)].slice(-MAX_STEPS),
    future: [],
    savedUndone: 0,
  };
}

/** Goes one step back; null when there is none. */
export function stepBack(steps: Steps, cv: CvState, name: string | null) {
  const target = steps.past.at(-1);
  if (!target) {
    return null;
  }

  const left = newStep(cv, target.name === null ? null : name, null);
  return {
    target,
    steps: {
      past: sealSteps(steps.past.slice(0, -1)),
      future: [left, ...steps.future],
      savedUndone: 0,
    } satisfies Steps,
  };
}

/** Goes one undone step forward; null when there is none. */
export function stepForward(steps: Steps, cv: CvState, name: string | null) {
  const target = steps.future[0];
  if (!target || steps.savedUndone > 0) {
    return null;
  }

  const left = newStep(cv, target.name === null ? null : name, null);
  return {
    target,
    steps: {
      past: [...steps.past, left],
      future: steps.future.slice(1),
      savedUndone: 0,
    } satisfies Steps,
  };
}

/**
 * Moves the steps onto another saved version, so that Undo does not take back what was changed
 * elsewhere. Ends at the first step that changed the same place: it cannot be told apart any more.
 */
export function rebaseSteps(steps: Steps, from: CvState, to: CvState): Steps {
  const rebase = (list: Step[]) => {
    const moved: Step[] = [];
    for (const step of list) {
      const merged = mergeCvVersions(
        { cv: from, name: '' },
        { cv: step.cv, name: '' },
        { cv: to, name: '' },
      );
      if (merged.conflict) {
        break;
      }

      moved.push({ ...step, cv: merged.cv, field: null });
    }

    return moved;
  };

  return {
    past: rebase([...steps.past].reverse()).reverse(),
    future: steps.savedUndone > 0 ? [] : rebase(steps.future),
    savedUndone: 0,
  };
}

/** The steps made after the one with this ID (edits typed while a request was running). */
export const stepsAfter = (past: Step[], id: number) => past.filter((step) => step.id > id);

/** The newest ID given so far. */
export const newestStepId = () => lastId;
