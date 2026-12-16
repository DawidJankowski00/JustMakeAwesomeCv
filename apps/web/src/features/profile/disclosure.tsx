import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { buttonClass } from '../../shared/ui/styles';

const KEY = 'jmac:profile:more';

function readOpen(): boolean {
  try {
    return localStorage.getItem(KEY) === '1';
  } catch {
    return false;
  }
}

function writeOpen(open: boolean): void {
  try {
    localStorage.setItem(KEY, open ? '1' : '0');
  } catch {
    // Blocked or full storage: the choice is only not remembered.
  }
}

/** The optional fields of a form, folded under a button that says how many are filled in. */
export function MoreDetails({
  filled,
  force,
  children,
}: {
  filled: number;
  /** A folded field has to be corrected. */
  force: boolean;
  children: ReactNode;
}) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(readOpen);
  const contentId = useId();
  const shown = open || force;

  return (
    <div className="grid gap-4 sm:col-span-2">
      <div>
        <button
          type="button"
          className={buttonClass}
          aria-expanded={shown}
          aria-controls={contentId}
          onClick={() => {
            setOpen(!shown);
            writeOpen(!shown);
          }}
        >
          {filled > 0 ? t('profile.moreFilled', { n: filled }) : t('profile.moreDetails')}{' '}
          <span aria-hidden="true">{shown ? '▴' : '▾'}</span>
        </button>
      </div>
      <div id={contentId} hidden={!shown}>
        <div className="grid gap-4 sm:grid-cols-2">{children}</div>
      </div>
    </div>
  );
}

/** A button with the rarely used actions of an entry under it. Escape and a click elsewhere close it. */
export function MoreActions({ name, children }: { name: string; children: ReactNode }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  const contentId = useId();

  useEffect(() => {
    if (!open) {
      return;
    }

    const onPointerDown = (event: PointerEvent) => {
      if (event.target instanceof Node && !root.current?.contains(event.target)) {
        setOpen(false);
      }
    };
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setOpen(false);
        button.current?.focus();
      }
    };
    document.addEventListener('pointerdown', onPointerDown);
    document.addEventListener('keydown', onKeyDown);
    return () => {
      document.removeEventListener('pointerdown', onPointerDown);
      document.removeEventListener('keydown', onKeyDown);
    };
  }, [open]);

  return (
    <div ref={root} className="relative">
      <button
        ref={button}
        type="button"
        className={buttonClass}
        aria-label={t('profile.moreNamed', { name })}
        aria-expanded={open}
        aria-controls={contentId}
        onClick={() => {
          setOpen(!open);
        }}
      >
        {t('profile.more')} <span aria-hidden="true">▾</span>
      </button>
      <div
        id={contentId}
        hidden={!open}
        className="absolute top-full right-0 z-20 mt-1 rounded-lg border border-slate-200 bg-white p-2 whitespace-nowrap shadow-lg"
      >
        <div className="grid gap-2">{children}</div>
      </div>
    </div>
  );
}
