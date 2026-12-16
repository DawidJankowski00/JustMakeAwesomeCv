import { useEffect, useId, useRef, useState, type ReactNode } from 'react';
import { buttonClass } from './hooks';

const KEY = 'jmac:offers:open';

function readOpened(): string[] {
  try {
    const value: unknown = JSON.parse(localStorage.getItem(KEY) ?? '[]');
    return Array.isArray(value) ? value.filter((id) => typeof id === 'string') : [];
  } catch {
    return [];
  }
}

function writeOpened(id: string, open: boolean): void {
  const others = readOpened().filter((other) => other !== id);
  try {
    localStorage.setItem(KEY, JSON.stringify(open ? [...others, id] : others));
  } catch {
    // Blocked or full storage: the card is only not remembered.
  }
}

/** A card of the offer's page that starts folded and stays as the user left it, on every offer. */
export function FoldCard({
  id,
  title,
  note,
  children,
}: {
  /** What the card is remembered by. */
  id: string;
  title: string;
  /** What is inside, in a few words, e.g. the number of files. */
  note?: string | undefined;
  children: ReactNode;
}) {
  const [open, setOpen] = useState(() => readOpened().includes(id));
  const titleId = useId();
  const contentId = useId();

  return (
    <section aria-labelledby={titleId} className="rounded-xl border border-slate-200 bg-white p-6">
      <h2 className="text-xl font-semibold">
        <button
          type="button"
          className="flex w-full items-center justify-between gap-4 rounded text-left focus-visible:outline-2 focus-visible:outline-offset-4 focus-visible:outline-blue-600"
          aria-expanded={open}
          aria-controls={contentId}
          onClick={() => {
            setOpen(!open);
            writeOpened(id, !open);
          }}
        >
          <span id={titleId}>{title}</span>
          <span className="text-sm font-normal text-slate-600">
            {note} <span aria-hidden="true">{open ? '▴' : '▾'}</span>
          </span>
        </button>
      </h2>
      <div id={contentId} hidden={!open}>
        {children}
      </div>
    </section>
  );
}

/** A button with rarely used actions under it. Escape and a click elsewhere close it. */
export function MoreActions({ label, children }: { label: string; children: ReactNode }) {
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
        aria-expanded={open}
        aria-controls={contentId}
        onClick={() => {
          setOpen(!open);
        }}
      >
        {label} <span aria-hidden="true">▾</span>
      </button>
      <div
        id={contentId}
        hidden={!open}
        className="absolute left-0 top-full z-20 mt-1 whitespace-nowrap rounded-lg sm:left-auto sm:right-0 border border-slate-200 bg-white p-2 shadow-lg"
      >
        {children}
      </div>
    </div>
  );
}
