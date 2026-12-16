import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';

export interface MenuEntry {
  key: string;
  label: ReactNode;
  onSelect: () => void;
  /** Removes something: last, apart from the others. */
  danger?: boolean;
}

/**
 * The rarely used tools of the editor behind one button. Keyboard: Enter, Space or an arrow opens it, the arrows, Home
 * and End move, Escape closes it and gives the focus back, Tab leaves it.
 */
export function MoreMenu({ entries }: { entries: MenuEntry[] }) {
  const { t } = useTranslation();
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
    <div className="more" ref={root} onKeyDown={onKeyDown}>
      <button
        ref={button}
        type="button"
        className="btn ghost"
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
        {t('editor.more')} <span aria-hidden="true">▾</span>
      </button>
      {open && (
        <div id={menuId} className="more-menu" role="menu" aria-label={t('editor.more')}>
          {ordered.map((entry, index) => (
            <div key={entry.key} role="none">
              {entry.danger && index > 0 && !ordered[index - 1]?.danger && (
                <div className="more-line" role="separator" />
              )}
              <button
                type="button"
                role="menuitem"
                tabIndex={-1}
                className={entry.danger ? 'danger' : undefined}
                onClick={() => {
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
