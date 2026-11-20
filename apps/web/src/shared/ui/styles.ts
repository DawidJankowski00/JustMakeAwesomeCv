/** Tailwind classes of the common controls, shared by the feature pages. */
export const buttonClass =
  'rounded-md border border-slate-300 bg-white px-3 py-1.5 text-sm hover:bg-slate-100 focus-visible:outline-2 focus-visible:outline-blue-600 disabled:opacity-60';
export const primaryClass =
  'rounded-md bg-blue-700 px-4 py-2 font-semibold text-white hover:bg-blue-800 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-700 disabled:opacity-60';
export const inputClass =
  'mt-1 w-full rounded-md border border-slate-300 bg-white px-3 py-2 focus-visible:outline-2 focus-visible:outline-blue-600';
/**
 * Scroll box of a wide table. `min-w-0` lets it shrink inside grid and flex layouts, and `relative`
 * keeps the absolutely positioned `sr-only` cells inside it (otherwise they widen the whole page).
 */
export const tableWrapClass =
  'relative min-w-0 overflow-x-auto rounded-xl border border-slate-200 bg-white';
