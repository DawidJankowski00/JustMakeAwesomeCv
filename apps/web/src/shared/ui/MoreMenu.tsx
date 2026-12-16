import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from 'react';
import { buttonClass } from './styles';

export interface MenuEntry {
  key: string;
  label: ReactNode;
  onSelect: () => void;
  /** Removes something: last, apart from the others. */
  danger?: boolean;
  /** Cannot be chosen now; the keyboard still finds it. */
  disabled?: boolean;
}

const itemClass =
  'w-full cursor-pointer rounded-md px-2.5 py-2 text-left text-sm aria-disabled:cursor-default aria-disabled:opacity-60 hover:bg-blue-50 focus:bg-blue-50 focus:outline-none focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-blue-600';

const alignClass = {
  left: 'left-0',
  right: 'left-0 sm:left-auto sm:right-0',
  'always-right': 'right-0',
};

/**
 * The rarely used tools of a page behind one button. Keyboard: Enter, Space or an arrow opens it, the arrows, Home
 * and End move, Escape closes it and gives the focus back, Tab leaves it.
 */
export function MoreMenu({
  entries,
  label,
  name,
  align = 'left',
  className = buttonClass,
}: {
  entries: MenuEntry[];
  label: string;
  /** Tells apart the menus of one page; starts with the label. */
  name?: string;
  /**
   * The side of the button the menu lines up with: 'right' is the left one on a narrow screen, for a button that moves
   * to the left there; 'always-right' is for a button that stays on the right.
   */
  align?: 'left' | 'right' | 'always-right';
  /** The look of the button. */
  className?: string;
}) {
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  const focusOnOpen = useRef<'first' | 'last'>('first');
  const menuId = useId();
  const ordered = [...entries.filter((e) => !e.danger), ...entries.filter((e) => e.danger)];

  const items = () => [...(root.current?.querySelectorAll<HTMLElement>('[role="menuitem"]') ?? [])];

  useEffect(() => {
    if (!open) {
      return;
    }

    items()
      .at(focusOnOpen.current === 'last' ? -1 : 0)
      ?.focus();
    const onPointerDown = (event: PointerEvent) => {
      if (event.target instanceof Node && !root.current?.contains(event.target)) {
        setOpen(false);
      }
    };
    document.addEventListener('pointerdown', onPointerDown);
    return () => {
      document.removeEventListener('pointerdown', onPointerDown);
    };
  }, [open]);

  const show = (focus: 'first' | 'last') => {
    focusOnOpen.current = focus;
    setOpen(true);
  };

  const onKeyDown = (event: KeyboardEvent) => {
    if (!open) {
      if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
        event.preventDefault();
        show(event.key === 'ArrowUp' ? 'last' : 'first');
      }

      return;
    }

    const all = items();
    const index = all.findIndex((item) => item === document.activeElement);
    const next = {
      ArrowDown: (index + 1) % all.length,
      ArrowUp: (index <= 0 ? all.length : index) - 1,
      Home: 0,
      End: all.length - 1,
    }[event.key];
    if (next !== undefined) {
      event.preventDefault();
      all[next]?.focus();
    } else if (event.key === 'Escape') {
      event.preventDefault();
      setOpen(false);
      button.current?.focus();
    } else if (event.key === 'Tab') {
      setOpen(false);
    }
  };

  return (
    <div className="more relative" ref={root} onKeyDown={onKeyDown}>
      <button
        ref={button}
        type="button"
        className={className}
        aria-label={name}
        aria-haspopup="menu"
        aria-expanded={open}
        aria-controls={open ? menuId : undefined}
        onClick={() => {
          if (open) {
            setOpen(false);
          } else {
            show('first');
          }
        }}
      >
        {label} <span aria-hidden="true">▾</span>
      </button>
      {open && (
        <div
          id={menuId}
          className={`more-menu absolute top-full z-30 mt-1 w-max min-w-40 max-w-60 rounded-lg border border-slate-200 bg-white p-1.5 shadow-lg ${alignClass[align]}`}
          role="menu"
          aria-label={name ?? label}
        >
          {ordered.map((entry, index) => (
            <div key={entry.key} role="none">
              {entry.danger && index > 0 && !ordered[index - 1]?.danger && (
                <div className="mx-1 my-1.5 border-t border-slate-200" role="separator" />
              )}
              <button
                type="button"
                role="menuitem"
                tabIndex={-1}
                aria-disabled={entry.disabled ?? false}
                className={`${itemClass} ${entry.danger ? 'text-red-700' : ''}`}
                onClick={() => {
                  if (entry.disabled) {
                    return;
                  }

                  setOpen(false);
                  // A dialog that opens now gives the focus back here when it closes.
                  button.current?.focus();
                  entry.onSelect();
                }}
              >
                {entry.label}
              </button>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}
