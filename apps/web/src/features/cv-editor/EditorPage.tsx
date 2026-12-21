import {
  createTranslator,
  fileBaseName,
  hasContent,
  LISTS,
  listTemplates,
  parseCvDocument,
  toDocument,
  type CvState,
  type Language,
} from '@jmac/cv-engine';
import { useNavigate, useSearch } from '@tanstack/react-router';
import { useCallback, useEffect, useRef, useState, type ChangeEvent, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import type { CvFrameHandle } from '../../cv-frame/CvFrame';
import { useAuth } from '../../shared/auth';
import { openDesktopApp } from '../../shared/auth/desktopApp';
import { ListSection } from './components/ListSection';
import { LayoutCard } from './components/LayoutCard';
import { MoreMenu, type MenuEntry } from '../../shared/ui/MoreMenu';
import { PersonalCard } from './components/PersonalCard';
import { OpenFromAppDialog } from './components/OpenFromAppDialog';
import { PreviewPane } from './components/PreviewPane';
import { SavedModal } from './components/SavedModal';
import { SaveChoiceDialog } from './components/SaveChoiceDialog';
import { SaveToAppDialog, type SavedToApp } from './components/SaveToAppDialog';
import { StyleCard } from './components/StyleCard';
import {
  ConsentCard,
  ExtraCard,
  InterestsCard,
  SkillsCard,
  SummaryCard,
} from './components/TextCards';
import { Toast } from './components/Toast';
import { keepOnRefresh } from '../../shared/version/appVersion';
import { UndoRedoButtons } from './components/UndoRedoButtons';
import { keepGuestCv, leaveGuestCv, startPersistence, useEditorStore } from './store';
import { useGuestSteps, useStepShortcuts, type StepControls } from './useSteps';
import './editor.css';

function defaultCvName(cv: CvState): string {
  const parts = [cv.personal.fullName, cv.personal.title].map((s) => s.trim()).filter(Boolean);
  if (parts.length) {
    return parts.join(' — ');
  }

  const template = listTemplates(createTranslator(cv.settings.lang).t).find(
    ({ id }) => id === cv.settings.template,
  );
  return template
    ? createTranslator(cv.settings.lang).t(`tpl.${template.id}.label`, template.template.label)
    : 'CV';
}

function download(fileName: string, content: string) {
  const url = URL.createObjectURL(new Blob([content], { type: 'application/json' }));
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.click();
  setTimeout(() => {
    URL.revokeObjectURL(url);
  }, 1000);
}

/** Controls of a CV stored in the account, shown in place of the browser-only save actions. */
export interface CloudControls {
  toolbar: ReactNode;
  /** Ctrl+S */
  onSave: () => void;
  /** The first entries of the More menu. */
  menu: MenuEntry[];
  /** Undo and Redo of this CV, its saved changes included. */
  steps: StepControls;
  /** Optional right-side panel (Changes). */
  sidePanel?: ReactNode;
}

/**
 * The CV editor (successor of CVMaker). In guest mode everything stays in this browser; with `cloud`
 * the caller has loaded a CV of the account into the store and saves it.
 */
export function EditorPage({ cloud }: { cloud?: CloudControls } = {}) {
  const { t, i18n } = useTranslation();
  const cv = useEditorStore((s) => s.cv);
  const hydrated = useEditorStore((s) => s.hydrated);
  const source = useEditorStore((s) => s.source);
  const authStatus = useAuth((s) => s.status);
  const authKind = useAuth((s) => s.service?.kind);
  const isCloud = cloud !== undefined;
  const savedCount = useEditorStore((s) => s.saved.length);
  const storageError = useEditorStore((s) => s.storageError);
  const { hydrate, updateSettings, replace, loadSample, clear, saveCurrent, showToast } =
    useEditorStore.getState();
  const preview = useRef<CvFrameHandle>(null);
  const importFile = useRef<HTMLInputElement>(null);
  const [savedOpen, setSavedOpen] = useState(false);
  const [choosingSave, setChoosingSave] = useState(false);
  const navigate = useNavigate();
  // Saving to the app or opening from it, also after signing in (the address keeps what was asked for).
  const { app, print: printAtOnce } = useSearch({ strict: false });
  const appAction = !isCloud && authStatus === 'signedIn' ? app : undefined;
  const closeApp = () => void navigate({ to: '/editor', search: {}, replace: true });
  // A CV that was just saved with "Save and download PDF" is printed as soon as it is laid out.
  const [showPreview, setShowPreview] = useState(printAtOnce === true);
  const [printRequested, setPrintRequested] = useState(printAtOnce === true);
  const lang = cv.settings.lang;

  useEffect(() => {
    if (isCloud) {
      return;
    }

    const stopKeeping = keepOnRefresh(keepGuestCv);
    const stop = startPersistence();
    if (useEditorStore.getState().source !== 'guest') {
      void hydrate();
    }

    return () => {
      stopKeeping();
      stop();
    };
  }, [hydrate, isCloud]);

  useEffect(() => {
    void useAuth.getState().init();
  }, []);

  useEffect(() => {
    void i18n.changeLanguage(lang);
    document.documentElement.lang = lang;
  }, [i18n, lang]);

  useEffect(() => {
    if (storageError) {
      showToast(t('editor.saveFailed'));
    }
  }, [storageError, showToast, t]);

  const print = useCallback(() => {
    if (preview.current) {
      preview.current.print();
    } else {
      // On narrow screens the preview is hidden and not rendered: show it and print once it is laid out.
      setShowPreview(true);
      setPrintRequested(true);
    }
  }, [setShowPreview, setPrintRequested]);
  const onPrinted = useCallback(() => {
    setPrintRequested(false);
    if (printAtOnce) {
      // Loading the page again does not print again.
      void navigate({ to: '.', search: {}, replace: true });
    }
  }, [navigate, printAtOnce]);

  const guestSteps = useGuestSteps();
  const steps = cloud?.steps ?? guestSteps;
  useStepShortcuts(steps);

  const onSave = cloud?.onSave;

  // Ctrl+P prints the CV pages, not the editor; Ctrl+S saves a CV of the account.
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (!(event.ctrlKey || event.metaKey)) {
        return;
      }

      const key = event.key.toLowerCase();
      if (key === 'p') {
        event.preventDefault();
        print();
      } else if (key === 's' && onSave) {
        event.preventDefault();
        onSave();
      }
    };

    window.addEventListener('keydown', onKey);
    return () => {
      window.removeEventListener('keydown', onKey);
    };
  }, [print, onSave]);

  const onImport = (event: ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) {
      return;
    }

    void file.text().then((text) => {
      const result = parseCvDocument(text, lang);
      if (result.ok) {
        replace(result.state);
      } else {
        window.alert(t('alert.import'));
      }
    });
  };

  const openAppCv = (id: string) => {
    // The guest CV stays in this browser. When the browser could not store it, opening another CV would lose it.
    if (storageError && hasContent(cv) && !window.confirm(t('appCv.openLoses'))) {
      return;
    }

    void navigate({ to: '/editor/$cvId', params: { cvId: id } });
  };

  const onSavedToApp = async (saved: SavedToApp, withPdf: boolean) => {
    showToast(
      t(saved.mainFailed ? 'appCv.savedNotMain' : 'appCv.saved', {
        name: saved.name,
        n: saved.versionNo,
      }),
    );
    if (!saved.unchanged) {
      // Edits made while it was saving are only here: stay on the guest CV.
      closeApp();
      if (withPdf) {
        print();
      }

      return;
    }

    // It is in the app now: edited there, and not offered again as a CV of this browser.
    await leaveGuestCv();
    await navigate({
      to: '/editor/$cvId',
      params: { cvId: saved.id },
      search: withPdf ? { print: true } : {},
      replace: true,
    });
  };

  const openApp = (action: 'save' | 'open') => {
    void navigate({ to: '/editor', search: { app: action } });
  };

  // Comes back to the same step after signing in.
  const signInAnd = (redirect: string) => {
    if (authKind === 'local') {
      openDesktopApp(redirect);
    }

    void navigate({ to: '/signin', search: { redirect } });
  };

  const keepCopy = () => {
    const name = window.prompt(t('saved.promptName'), defaultCvName(cv));
    if (name === null) {
      return;
    }

    const entry = saveCurrent(name.trim() || defaultCvName(cv));
    showToast(t('saved.toastSaved', { name: entry.name }));
  };

  const switchLanguage = (next: Language) => {
    if (next !== lang) {
      updateSettings({ lang: next });
    }
  };

  const guestEntries: MenuEntry[] = isCloud
    ? []
    : [
        ...(authStatus === 'signedIn' || authStatus === 'signedOut'
          ? [
              {
                key: 'open',
                label: t('appCv.openButton'),
                onSelect: () => {
                  if (authStatus === 'signedIn') {
                    openApp('open');
                  } else {
                    signInAnd('/editor?app=open');
                  }
                },
              },
            ]
          : []),
        {
          key: 'saved',
          label: savedCount > 0 ? `${t('btn.saved')} (${String(savedCount)})` : t('btn.saved'),
          onSelect: () => {
            setSavedOpen(true);
          },
        },
        { key: 'copy', label: t('editor.keepCopy'), onSelect: keepCopy },
        ...(authStatus === 'signedOut'
          ? [
              {
                key: 'signIn',
                label: t('guest.signIn'),
                onSelect: () => {
                  signInAnd('/cvs');
                },
              },
            ]
          : []),
      ];

  const more: MenuEntry[] = [
    ...(cloud?.menu ?? []),
    ...guestEntries,
    {
      key: 'sample',
      label: t('btn.sample'),
      onSelect: () => {
        if (!hasContent(cv) || window.confirm(t('confirm.sample'))) {
          loadSample();
        }
      },
    },
    {
      key: 'export',
      label: t('btn.export'),
      onSelect: () => {
        download(`${fileBaseName(cv)}.json`, JSON.stringify(toDocument(cv), null, 2));
      },
    },
    {
      key: 'import',
      label: t('btn.import'),
      onSelect: () => {
        importFile.current?.click();
      },
    },
    {
      key: 'clear',
      label: t('btn.clear.title'),
      danger: true,
      onSelect: () => {
        if (window.confirm(t('confirm.clear'))) {
          clear();
        }
      },
    },
  ];

  if (!hydrated || (!isCloud && source !== 'guest')) {
    return <div className="cvmaker" aria-busy="true" />;
  }

  return (
    <div className={`cvmaker${showPreview ? ' show-preview' : ''}`}>
      <section className="topbar" aria-label={t('editor.toolbar')}>
        <div className="actions">
          {!isCloud && (
            <button
              type="button"
              className="btn"
              onClick={() => {
                if (authStatus === 'signedIn') {
                  openApp('save');
                } else {
                  setChoosingSave(true);
                }
              }}
            >
              {t('cloud.save')}
            </button>
          )}
          {cloud?.toolbar}
          <UndoRedoButtons {...steps} />
          <div className="lang-switch" role="group" aria-label="Language">
            {(['en', 'pl'] as const).map((code) => (
              <button
                key={code}
                type="button"
                className={code === lang ? 'active' : undefined}
                aria-pressed={code === lang}
                onClick={() => {
                  switchLanguage(code);
                }}
              >
                {code.toUpperCase()}
              </button>
            ))}
          </div>
          <MoreMenu entries={more} label={t('editor.more')} className="btn ghost" />
          <input
            ref={importFile}
            type="file"
            accept="application/json,.json"
            hidden
            aria-label={t('btn.import')}
            onChange={onImport}
          />
          <button type="button" className="btn primary" onClick={print}>
            {t('btn.pdf')}
          </button>
        </div>
      </section>

      <main className={`layout${cloud?.sidePanel ? ' with-changes' : ''}`}>
        <h1 className="sr-only">{t('editor.title')}</h1>
        <section className="editor" aria-label={t('card.personal')}>
          <StyleCard />
          <LayoutCard />
          <PersonalCard />
          <SummaryCard />
          {LISTS.map((def) => (
            <ListSection key={def.key} def={def} />
          ))}
          <SkillsCard />
          <InterestsCard />
          <ExtraCard />
          <ConsentCard />
          {/* Static markup from the built-in dictionary (<code>, <em>). */}
          <p className="footnote" dangerouslySetInnerHTML={{ __html: t('footnote') }} />
        </section>
        <PreviewPane ref={preview} printRequested={printRequested} onPrinted={onPrinted} />
        {cloud?.sidePanel}
      </main>

      <button
        type="button"
        className="btn primary mobile-toggle"
        onClick={() => {
          setShowPreview((on) => !on);
          window.scrollTo(0, 0);
        }}
      >
        {t(showPreview ? 'mobile.edit' : 'mobile.preview')}
      </button>

      {(savedOpen || appAction === 'generated') && (
        <SavedModal
          defaultName={defaultCvName(cv)}
          initialTab={appAction === 'generated' ? 'generated' : 'browser'}
          onLoadGenerated={(generated) => {
            openAppCv(generated.id);
          }}
          onClose={() => {
            setSavedOpen(false);
            if (appAction === 'generated') {
              closeApp();
            }
          }}
        />
      )}
      {choosingSave && (
        <SaveChoiceDialog
          onSaveToApp={
            authStatus === 'signedOut'
              ? () => {
                  signInAnd('/editor?app=save');
                }
              : undefined
          }
          onKeepCopy={() => {
            setChoosingSave(false);
            keepCopy();
          }}
          onClose={() => {
            setChoosingSave(false);
          }}
        />
      )}
      {appAction === 'save' && (
        <SaveToAppDialog
          defaultName={defaultCvName(cv)}
          onSaved={(saved, withPdf) => void onSavedToApp(saved, withPdf)}
          onClose={closeApp}
        />
      )}
      {appAction === 'open' && (
        <OpenFromAppDialog
          onOpen={(saved) => {
            openAppCv(saved.id);
          }}
          onClose={closeApp}
        />
      )}
      <Toast />
    </div>
  );
}
