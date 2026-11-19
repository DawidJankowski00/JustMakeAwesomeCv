import { createTranslator, exampleData, pageWord } from '@jmac/cv-engine';
import { forwardRef, useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useEditorStore } from '../store';
import { CvFrame, type CvFrameHandle, type PageLayoutInfo } from '../../../cv-frame/CvFrame';

interface PreviewPaneProps {
  /** Print as soon as the user's CV is laid out (the pane was hidden when printing was asked for). */
  printRequested: boolean;
  onPrinted: () => void;
}

/** Live A4 preview of the user's CV and, optionally, a filled-in example next to it. */
export const PreviewPane = forwardRef<CvFrameHandle, PreviewPaneProps>(function PreviewPane(
  { printRequested, onPrinted },
  ref,
) {
  const { t } = useTranslation();
  const cv = useEditorStore((s) => s.cv);
  const updateSettings = useEditorStore((s) => s.updateSettings);
  const pane = useRef<HTMLElement>(null);
  const [paneWidth, setPaneWidth] = useState(0);
  const [layout, setLayout] = useState<PageLayoutInfo>({ count: 1, scale: 1, failed: false });

  useEffect(() => {
    const element = pane.current;
    if (!element) {
      return;
    }

    const observer = new ResizeObserver(() => {
      setPaneWidth(element.clientWidth);
    });
    observer.observe(element);
    setPaneWidth(element.clientWidth);
    return () => {
      observer.disconnect();
    };
  }, []);

  const showExample = cv.settings.showExample;
  const available = paneWidth - 48;
  // Side by side when there is room, otherwise the example goes below.
  const sideBySide = showExample && available >= 640;
  const columnWidth = Math.max(120, sideBySide ? (available - 24) / 2 : available);
  const target = Number(cv.settings.fit) || 0;
  const example = useMemo(
    () => (showExample ? exampleData(cv.settings, createTranslator(cv.settings.lang).t) : null),
    [showExample, cv.settings],
  );

  const translate = createTranslator(cv.settings.lang).t;
  let info = t('page.count', { n: layout.count, pages: pageWord(layout.count, translate) });
  if (layout.scale < 1) {
    info += ' · ' + t('fit.scaled', { p: Math.round(layout.scale * 100) });
  }

  const crowded = !target && layout.count > 2;
  if (layout.failed) {
    info += t('fit.fail');
  } else if (crowded) {
    info += t('page.warn');
  }

  return (
    <section className="preview-pane" ref={pane} aria-label={t('preview.yours')}>
      <div className="preview-status">
        <span className={`page-info${layout.failed || crowded ? ' warn' : ''}`} role="status">
          {info}
        </span>
        <button
          type="button"
          className={`btn small${showExample ? ' active' : ''}`}
          aria-pressed={showExample}
          onClick={() => {
            updateSettings({ showExample: !showExample });
          }}
        >
          {t(showExample ? 'btn.hideExample' : 'btn.showExample')}
        </button>
      </div>
      <div className={`pages${showExample && !sideBySide ? ' stacked' : ''}`}>
        <div className="page-col">
          <div className="page-label">{t('preview.yours')}</div>
          {paneWidth > 0 && (
            <CvFrame
              ref={ref}
              cv={cv}
              target={target}
              width={columnWidth}
              title={t('preview.yours')}
              onLayout={setLayout}
              printRequested={printRequested}
              onPrinted={onPrinted}
            />
          )}
        </div>
        {example && paneWidth > 0 && (
          <div className="page-col example-col">
            <div className="page-label example">{t('preview.example')}</div>
            <CvFrame
              cv={example}
              target={0}
              width={columnWidth}
              title={t('preview.example')}
              example
            />
          </div>
        )}
      </div>
    </section>
  );
});
