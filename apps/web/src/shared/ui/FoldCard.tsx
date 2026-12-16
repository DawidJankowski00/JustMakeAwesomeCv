import { useId, type ReactNode, type Ref } from 'react';
import { useFold, type FoldStore } from './folds';

interface FoldCardClasses {
  card: string;
  title?: string;
  button?: string;
  /** The note and the arrow. */
  side?: string;
}

const PAGE_CLASSES: FoldCardClasses = {
  card: 'rounded-xl border border-slate-200 bg-white p-6',
  title: 'text-xl font-semibold',
  button:
    'flex w-full items-center justify-between gap-4 rounded text-left focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-blue-600',
  side: 'text-sm font-normal text-slate-600',
};

/** A card that folds under its title and stays as the user left it. Folded, it says in a few words what is inside. */
export function FoldCard({
  store,
  id,
  title,
  titleId,
  note,
  defaultOpen = false,
  region = true,
  classes = PAGE_CLASSES,
  ref,
  children,
}: {
  store: FoldStore;
  /** What the card is remembered by. */
  id: string;
  title: string;
  /** The id of the title, for a field that is named by it. */
  titleId?: string | undefined;
  /** What is inside, e.g. the number of files; shown while the card is folded. */
  note?: ReactNode;
  /** Used until the user opens or folds the card. */
  defaultOpen?: boolean;
  /** A landmark of the page, named by the title. */
  region?: boolean;
  classes?: FoldCardClasses;
  ref?: Ref<HTMLElement> | undefined;
  children: ReactNode;
}) {
  const [chosen, choose] = useFold(store, id);
  const ownTitleId = useId();
  const contentId = useId();
  const open = chosen ?? defaultOpen;
  const labelId = titleId ?? ownTitleId;

  return (
    <section ref={ref} aria-labelledby={region ? labelId : undefined} className={classes.card}>
      <h2 className={classes.title}>
        <button
          type="button"
          className={classes.button}
          aria-expanded={open}
          aria-controls={contentId}
          onClick={() => {
            choose(!open);
          }}
        >
          <span id={labelId}>{title}</span>
          <span className={classes.side}>
            {!open && note} <span aria-hidden="true">{open ? '▴' : '▾'}</span>
          </span>
        </button>
      </h2>
      <div id={contentId} hidden={!open}>
        {children}
      </div>
    </section>
  );
}
