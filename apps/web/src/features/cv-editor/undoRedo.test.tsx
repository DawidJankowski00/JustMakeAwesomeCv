import { emptyState, type CvState } from '@jmac/cv-engine';
import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { clear, set } from 'idb-keyval';
import { http } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { chooseFromMore } from '../../test/editorMenu';
import { FakeCvApi } from '../../test/fakeApi';
import { FakeOffersApi } from '../../test/fakeOffersApi';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';
import { resetCloudEditor, useCloudEditor } from './cloudStore';
import { findSavedStep } from './savedSteps';
import { stepTiming } from './steps';
import { resetEditorStore, useEditorStore } from './store';

const makeCv = (patch: Partial<CvState>): CvState => ({ ...emptyState('en'), ...patch });

const field = (name: string) => screen.getByRole('textbox', { name });
const summary = () => field('Profile summary');
const undo = () => screen.getByRole('button', { name: 'Undo' });
const redo = () => screen.getByRole('button', { name: 'Redo' });
const isOff = (button: HTMLElement) => {
  expect(button).toHaveAttribute('aria-disabled', 'true');
};

/** Types as one burst, whatever the speed of the computer. */
const type = (element: HTMLElement, value: string) => {
  const start = (element as HTMLInputElement).value;
  for (let i = 1; i <= value.length; i++) {
    fireEvent.change(element, { target: { value: start + value.slice(0, i) } });
  }
};

describe('Undo and Redo', () => {
  let api: FakeCvApi;

  beforeEach(async () => {
    resetEditorStore();
    resetCloudEditor();
    localStorage.clear();
    await clear();
    await i18n.changeLanguage('en');
    // A slow computer must not split the typing of a test into two steps.
    stepTiming.groupMs = 60_000;
    api = new FakeCvApi();
    server.use(...api.handlers(), ...new FakeOffersApi().handlers());
  });

  afterEach(() => {
    stepTiming.groupMs = 2_000;
  });

  describe('of a guest CV', () => {
    async function openGuest() {
      fakeAuth(null);
      await renderApp('/editor');
      await screen.findByRole('button', { name: 'Download PDF' });
      await waitFor(() => {
        expect(useEditorStore.getState().source).toBe('guest');
      });
    }

    it('take back the typing field by field and say which field is next', async () => {
      const user = userEvent.setup();
      await openGuest();
      isOff(undo());
      isOff(redo());

      type(field('Full name'), 'Ada');
      type(summary(), 'Engineer');
      expect(undo()).toHaveAccessibleDescription(/^Undo: Summary/);

      await user.click(undo());
      expect(summary()).toHaveValue('');
      expect(field('Full name')).toHaveValue('Ada');
      expect(undo()).toHaveAccessibleDescription(/^Undo: .*Full name/);
      expect(redo()).toHaveAccessibleDescription(/^Redo: Summary/);

      await user.click(undo());
      expect(field('Full name')).toHaveValue('');
      isOff(undo());

      await user.click(redo());
      await user.click(redo());
      expect(field('Full name')).toHaveValue('Ada');
      expect(summary()).toHaveValue('Engineer');
      isOff(redo());
    });

    it('start a new step after a pause in the same field', async () => {
      const user = userEvent.setup();
      await openGuest();
      type(summary(), 'One');
      stepTiming.groupMs = 0;
      fireEvent.change(summary(), { target: { value: 'One two' } });

      await user.click(undo());
      expect(summary()).toHaveValue('One');
    });

    it('work with Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z inside a text field, not with AltGr', async () => {
      await openGuest();
      type(summary(), 'Engineer');
      const press = (init: KeyboardEventInit) =>
        fireEvent.keyDown(summary(), { ctrlKey: true, ...init });

      // False: the browser's own undo of the field does not run too.
      expect(press({ key: 'z', altKey: true })).toBe(true);
      expect(summary()).toHaveValue('Engineer');
      expect(press({ key: 'z' })).toBe(false);
      expect(summary()).toHaveValue('');
      expect(press({ key: 'y' })).toBe(false);
      expect(summary()).toHaveValue('Engineer');
      press({ key: 'z' });
      press({ key: 'Z', shiftKey: true });
      expect(summary()).toHaveValue('Engineer');
      // Nothing left: the browser still must not undo on its own.
      expect(press({ key: 'y' })).toBe(false);
    });

    it('take back adding and removing an entry', async () => {
      await openGuest();
      const { addItem, setItemField, removeItem } = useEditorStore.getState();
      act(() => {
        addItem('languages');
        setItemField('languages', 0, 'name', 'Polish');
        removeItem('languages', 0);
      });
      const languages = () => useEditorStore.getState().cv.languages;

      fireEvent.click(undo());
      expect(languages()).toEqual([{ name: 'Polish' }]);
      fireEvent.click(undo());
      expect(languages()).toEqual([{}]);
      fireEvent.click(undo());
      expect(languages()).toEqual([]);
      fireEvent.click(redo());
      fireEvent.click(redo());
      expect(languages()).toEqual([{ name: 'Polish' }]);
    });

    it('bring the CV back after Clear and Load sample', async () => {
      vi.spyOn(window, 'confirm').mockReturnValue(true);
      const user = userEvent.setup();
      await openGuest();
      type(field('Full name'), 'Ada');

      await chooseFromMore(user, 'Load example');
      expect(field('Full name')).not.toHaveValue('Ada');
      await user.click(undo());
      expect(field('Full name')).toHaveValue('Ada');

      await chooseFromMore(user, 'Clear all fields');
      expect(field('Full name')).toHaveValue('');
      await user.click(undo());
      expect(field('Full name')).toHaveValue('Ada');
    });

    it('end Redo with a new edit', async () => {
      const user = userEvent.setup();
      await openGuest();
      type(summary(), 'Engineer');
      await user.click(undo());
      type(field('Full name'), 'Ada');
      isOff(redo());
    });
  });

  describe('of a CV of the account', () => {
    async function openCv(id: string) {
      fakeAuth();
      await renderApp(`/editor/${id}`);
      await screen.findByRole('textbox', { name: 'CV name' });
    }

    const undoRequests = () => api.requests.filter((r) => r.path.endsWith('/undo'));

    it('take back unsaved edits first, then the saved changes with their author, and redo them all', async () => {
      const user = userEvent.setup();
      const cv = api.seed('CV', makeCv({ summary: 'One' }), makeCv({ summary: 'Two' }));
      api.changeElsewhere(cv.id, makeCv({ summary: 'Two', skills: 'Python' }), undefined, 'Ai');
      await openCv(cv.id);
      type(field('Full name'), 'Ada');

      await waitFor(() => {
        expect(undo()).toHaveAccessibleDescription(/^Undo: .*Full name \(You\)/);
      });
      await user.click(undo());
      expect(field('Full name')).toHaveValue('');
      expect(undoRequests()).toHaveLength(0);
      expect(screen.getByText('Saved')).toBeInTheDocument();

      await waitFor(() => {
        expect(undo()).toHaveAccessibleDescription(/^Undo: Skills.* \(Assistant\)/);
      });
      await user.click(undo());
      await waitFor(() => {
        expect(undo()).toHaveAccessibleDescription(/^Undo: Summary \(You\)/);
      });
      expect(useEditorStore.getState().cv.skills).toBe('');
      expect(summary()).toHaveValue('Two');
      expect(await screen.findByText(/^Undone: Skills.* \(Assistant\)$/)).toBeInTheDocument();

      await user.click(undo());
      await waitFor(() => {
        expect(summary()).toHaveValue('One');
      });
      isOff(undo());

      // Forward in the reverse order: the saved changes, then the edit that was never saved.
      await user.click(redo());
      await waitFor(() => {
        expect(summary()).toHaveValue('Two');
      });
      await user.click(redo());
      await waitFor(() => {
        expect(useEditorStore.getState().cv.skills).toBe('Python');
      });
      expect(field('Full name')).toHaveValue('');
      await user.click(redo());
      expect(field('Full name')).toHaveValue('Ada');
      isOff(redo());
      expect(screen.getByText('Unsaved changes')).toBeInTheDocument();
    });

    it('go past a save, also of the name, and a new edit ends Redo of saved changes', async () => {
      const user = userEvent.setup();
      const cv = api.seed('CV', makeCv({ summary: 'One' }));
      await openCv(cv.id);
      isOff(undo());

      type(field('CV name'), ' 2');
      expect(undo()).toHaveAccessibleDescription(/^Undo: CV name \(You\)/);
      await user.click(undo());
      expect(field('CV name')).toHaveValue('CV');

      type(summary(), ' more');
      await user.click(screen.getByRole('button', { name: 'Save' }));
      await screen.findByText('Saved as version 2.');
      await user.click(undo());
      await waitFor(() => {
        expect(summary()).toHaveValue('One');
      });
      expect(api.current(cv.id)?.versionNo).toBe(3);
      await waitFor(() => {
        expect(redo()).toHaveAccessibleDescription(/^Redo: Summary \(You\)/);
      });

      type(field('Full name'), 'Ada');
      isOff(redo());
    });

    it('show a newer change first and undo it only when asked again', async () => {
      const user = userEvent.setup();
      const cv = api.seed('CV', makeCv({ summary: 'One' }), makeCv({ summary: 'Two' }));
      await openCv(cv.id);
      api.changeElsewhere(cv.id, makeCv({ summary: 'Three' }), undefined, 'Ai');

      await user.click(undo());
      expect(await screen.findByText(/nothing was undone/)).toBeInTheDocument();
      expect(summary()).toHaveValue('Three');
      expect(api.current(cv.id)?.versionNo).toBe(3);
      expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument();

      await user.click(undo());
      await waitFor(() => {
        expect(summary()).toHaveValue('Two');
      });
    });

    it('do not take back what changed elsewhere together with an unsaved edit', async () => {
      const user = userEvent.setup();
      const cv = api.seed('CV', makeCv({ summary: 'One' }));
      await openCv(cv.id);
      type(field('Full name'), 'Ada');
      api.changeElsewhere(cv.id, makeCv({ summary: 'From the chat' }), undefined, 'Ai');
      await act(async () => {
        await useCloudEditor.getState().checkRemote();
      });
      expect(summary()).toHaveValue('From the chat');

      await user.click(undo());
      expect(field('Full name')).toHaveValue('');
      expect(summary()).toHaveValue('From the chat');
      expect(useCloudEditor.getState().dirty).toBe(false);
    });

    it('keep what was typed while an undo was running, with its step', async () => {
      const user = userEvent.setup();
      const cv = api.seed('CV', makeCv({ summary: 'One' }), makeCv({ summary: 'Two' }));
      await openCv(cv.id);
      let release: () => void = () => undefined;
      const gate = new Promise<void>((resolve) => {
        release = resolve;
      });
      server.use(
        http.post('*/api/v1/cvs/:id/undo', async () => {
          await gate;
          return undefined;
        }),
      );

      await user.click(undo());
      type(field('Full name'), 'Ada');
      release();
      await waitFor(() => {
        expect(summary()).toHaveValue('One');
      });
      expect(field('Full name')).toHaveValue('Ada');

      await user.click(undo());
      expect(field('Full name')).toHaveValue('');
      expect(summary()).toHaveValue('One');
    });

    it('take back edits restored after a reload all at once', async () => {
      const user = userEvent.setup();
      const cv = api.seed('CV', makeCv({ summary: 'One' }), makeCv({ summary: 'Two' }));
      await set(`jmac:cv:draft:${cv.id}`, { name: 'CV', cv: makeCv({ summary: 'Draft' }) });
      await openCv(cv.id);
      expect(summary()).toHaveValue('Draft');

      await user.click(undo());
      expect(summary()).toHaveValue('Two');
      expect(undoRequests()).toHaveLength(0);
      await user.click(redo());
      expect(summary()).toHaveValue('Draft');
    });
  });

  it('find the saved change by the rules of the API', () => {
    // 1, 2, 3, undo to 2, undo to 1, a new change (6), undo to 1.
    const versions = [null, null, null, 2, 1, null, 1].map((standsForVersionNo, i) => ({
      id: String(i + 1),
      versionNo: i + 1,
      createdBy: 'User' as const,
      changeNote: null,
      createdAt: '2026-11-01T10:00:00Z',
      standsForVersionNo,
    }));
    const at = (no: number, direction: 'undo' | 'redo') =>
      findSavedStep(versions.slice(0, no), no, direction)?.versionNo;

    expect([1, 2, 3, 4, 5, 6, 7].map((no) => at(no, 'undo'))).toEqual([
      undefined,
      2,
      3,
      2,
      undefined,
      6,
      undefined,
    ]);
    expect([1, 2, 3, 4, 5, 6, 7].map((no) => at(no, 'redo'))).toEqual([
      undefined,
      undefined,
      undefined,
      3,
      2,
      undefined,
      6,
    ]);
  });
});
