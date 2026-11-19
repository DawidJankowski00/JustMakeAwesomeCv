import { createTranslator, fileBaseName, renderCv, type CvState } from '@jmac/cv-engine';
import {
  forwardRef,
  useCallback,
  useEffect,
  useImperativeHandle,
  useMemo,
  useRef,
  useState,
} from 'react';
import { frameDocument } from '../../../cv-frame/frameDocument';

export interface PageLayoutInfo {
  count: number;
  scale: number;
  failed: boolean;
}

export interface CvFrameHandle {
  /** Prints the CV pages (the browser's "Save as PDF" creates the PDF). */
  print: () => void;
}

interface CvFrameProps {
  cv: CvState;
  /** Target page count for "fit to pages" (0 = natural length). */
  target: number;
  /** Available width in CSS pixels; the A4 pages are scaled down to it. */
  width: number;
  title: string;
  example?: boolean;
  onLayout?: (info: PageLayoutInfo) => void;
  /** Prints once the next layout is done (used when the preview was hidden when printing was asked for). */
  printRequested?: boolean;
  onPrinted?: () => void;
}

/** Prints the frame; its document title becomes the default PDF file name. */
function printFrame(frame: HTMLIFrameElement | null, cv: CvState): void {
  const win = frame?.contentWindow;
  if (!win) {
    return;
  }

  win.document.title = fileBaseName(cv);
  win.focus();
  win.print();
}

/**
 * Renders a CV into an isolated iframe: the template styles cannot leak into the app and the app styles
 * cannot change the CV. The iframe runs no scripts; this component lays the pages out from outside.
 */
export const CvFrame = forwardRef<CvFrameHandle, CvFrameProps>(function CvFrame(
  { cv, target, width, title, example = false, onLayout, printRequested = false, onPrinted },
  ref,
) {
  const frame = useRef<HTMLIFrameElement>(null);
  const [loaded, setLoaded] = useState(false);
  const [fontsVersion, setFontsVersion] = useState(0);
  const srcDoc = useMemo(() => frameDocument('en'), []);
  const latest = useRef({ cv, target, width, example, onLayout, printRequested, onPrinted });
  latest.current = { cv, target, width, example, onLayout, printRequested, onPrinted };

  const render = useCallback(() => {
    const doc = frame.current?.contentDocument;
    const container = doc?.getElementById('cv');
    if (!doc || !container || !frame.current) {
      return;
    }

    const {
      cv: data,
      target: pages,
      width: available,
      example: isExample,
      onLayout: report,
    } = latest.current;
    doc.documentElement.lang = data.settings.lang;
    doc.body.classList.toggle('example', isExample);
    const result = renderCv(container, data, createTranslator(data.settings.lang).t, pages);

    container.style.transform = '';
    const w = container.offsetWidth;
    const h = container.offsetHeight;
    const scale = w > 0 ? Math.min(1, available / w) : 1;
    container.style.transform = `scale(${String(scale)})`;
    frame.current.style.width = `${String(Math.round(w * scale))}px`;
    frame.current.style.height = `${String(Math.ceil(h * scale))}px`;
    report?.(result);
    if (latest.current.printRequested) {
      latest.current.onPrinted?.();
      printFrame(frame.current, data);
    }
  }, []);

  // Waits until the srcdoc document is ready. The iframe "load" event is not used because it can fire
  // before React attaches its handler (seen on full page reloads).
  useEffect(() => {
    let handle: ReturnType<typeof setTimeout> | undefined;
    const check = () => {
      const doc = frame.current?.contentDocument;
      if (doc?.readyState === 'complete' && doc.getElementById('cv')) {
        setLoaded(true);
      } else {
        handle = setTimeout(check, 30);
      }
    };

    check();
    return () => {
      clearTimeout(handle);
    };
  }, []);

  // Page breaks depend on text metrics: lay out again once web fonts have loaded (also after a font switch).
  useEffect(() => {
    const fonts = loaded ? frame.current?.contentDocument?.fonts : undefined;
    if (!fonts) {
      return;
    }

    let active = true;
    const relayout = () => {
      if (active) {
        setFontsVersion((v) => v + 1);
      }
    };
    void fonts.ready.then(relayout);
    fonts.addEventListener('loadingdone', relayout);
    return () => {
      active = false;
      fonts.removeEventListener('loadingdone', relayout);
    };
  }, [loaded]);

  useEffect(() => {
    if (!loaded) {
      return;
    }

    // Batches quick successive edits; setTimeout (not requestAnimationFrame) also runs in background tabs.
    const handle = setTimeout(render, 16);
    return () => {
      clearTimeout(handle);
    };
  }, [loaded, cv, target, width, example, fontsVersion, printRequested, render]);

  useImperativeHandle(
    ref,
    () => ({
      print: () => {
        printFrame(frame.current, latest.current.cv);
      },
    }),
    [],
  );

  return (
    <iframe
      ref={frame}
      className="preview-frame"
      title={title}
      srcDoc={srcDoc}
      sandbox="allow-same-origin allow-modals"
      tabIndex={example ? -1 : 0}
      aria-hidden={example || undefined}
    />
  );
});
