import { useId, useState, type ReactNode, type Ref } from 'react';
import { useTranslation } from 'react-i18next';
import { readFold, writeFold } from '../folds';

/**
 * A section of the form that folds. It starts as the user left it the last time; otherwise the sections every CV needs
 * are open and an optional one is open only when it holds something. A closed section says whether it is filled in.
 */
export function FoldCard({
  id,
  title,
  titleId,
  optional = false,
  filled = false,
  note,
  ref,
  children,
}: {
  /** What the section is remembered by. */
  id: string;
  title: string;
  /** The id of the title, for a field that is named by it. */
  titleId?: string;
  optional?: boolean;
  filled?: boolean;
  /** Shown next to the title of a closed section instead of "filled in", e.g. how many entries it has. */
  note?: string;
  ref?: Ref<HTMLDivElement>;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const contentId = useId();
  const [chosen, setChosen] = useState(() => readFold(id));
  // Stays true: a section does not close under the user who empties it.
  const [wasFilled, setWasFilled] = useState(filled);
  if (filled && !wasFilled) {
    setWasFilled(true);
  }

  const open = chosen ?? (!optional || wasFilled);

  return (
    <div className="card fold" ref={ref}>
      <h2>
        <button
          type="button"
          aria-expanded={open}
          aria-controls={contentId}
          onClick={() => {
            setChosen(!open);
            writeFold(id, !open);
          }}
        >
          <span id={titleId}>{title}</span>
          <span className="fold-side">
            {!open && filled && <small>{note ?? t('editor.filled')}</small>}
            <span className="fold-arrow" aria-hidden="true">
              {open ? '▴' : '▾'}
            </span>
          </span>
        </button>
      </h2>
      <div id={contentId} hidden={!open}>
        {children}
      </div>
    </div>
  );
}
