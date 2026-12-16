import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import i18n from '../../i18n';
import { fakeAuth } from '../../test/auth';
import { server } from '../../test/server';
import { renderApp } from '../../test-utils';

const emptyProfile = {
  skills: [],
  experiences: [],
  projects: [],
  certifications: [],
  educations: [],
  languages: [],
};

const experience = {
  id: '33333333-3333-3333-3333-333333333333',
  kind: 'Experience',
  status: 'Pending',
  match: 'New',
  matchedEntryId: null,
  matchedEntryName: null,
  savedEntryId: null,
  sourceKind: 'document',
  sourceLabel: 'alex.pdf',
  sourceUrl: null,
  title: 'Platform Engineer, Contoso',
  evidence: 'Platform Engineer at Contoso',
  skill: null,
  project: null,
  warnings: [],
  createdAt: '2026-12-01T10:00:00Z',
  resolvedAt: null,
  experience: {
    role: 'Platform Engineer',
    company: 'Contoso',
    location: 'Gdansk',
    start: '2019',
    end: '2021',
    tech: 'Terraform',
    bullets: [{ textPl: null, textEn: 'Moved 12 services.' }],
  },
};

describe('proposals from a CV or LinkedIn PDF', () => {
  beforeEach(async () => {
    localStorage.clear();
    await i18n.changeLanguage('en');
    fakeAuth();
  });

  it('sends the PDF, then its text, and shows the summary and the facts of a position', async () => {
    const user = userEvent.setup();
    let pending: unknown[] = [];
    const sent: { type: string | null; size: number }[] = [];
    let documentRequest: unknown = null;

    server.use(
      http.get('*/api/v1/profile', () => HttpResponse.json(emptyProfile)),
      http.get('*/api/v1/profile/proposals', () =>
        HttpResponse.json({
          pending,
          autoSaved: [],
          recentResolved: [],
          settings: { autoSaveNew: true },
        }),
      ),
      http.post('*/api/v1/profile/proposals/document-text', async ({ request }) => {
        sent.push({
          type: request.headers.get('Content-Type'),
          size: (await request.arrayBuffer()).byteLength,
        });
        return HttpResponse.json({ text: 'Platform Engineer at Contoso', pages: 1 });
      }),
      http.post('*/api/v1/profile/proposals/from-document', async ({ request }) => {
        documentRequest = await request.json();
        pending = [experience];
        return HttpResponse.json({
          source: 'alex.pdf',
          language: 'en',
          created: [experience],
          autoSaved: [],
          skippedIdentical: 2,
          skippedPending: 1,
          refused: [{ kind: 'skill', name: 'Rust', reason: 'quote_not_in_text' }],
          unknownSkills: ['Quantum Basket Weaving'],
          notices: [],
        });
      }),
    );

    await renderApp('/profile?section=import&open=pdf');
    await user.upload(
      await screen.findByLabelText('Add from a PDF (your CV or LinkedIn profile)'),
      new File(['%PDF-1.7 fake'], 'alex.pdf', { type: 'application/pdf' }),
    );

    expect(
      await screen.findByText(
        'From the PDF: 1 proposal(s) to review, 0 saved, 3 you already have, 1 not used (not written in the file or about someone else). Not in the technology list (add them in Skills if you want): Quantum Basket Weaving.',
      ),
    ).toBeInTheDocument();
    expect(sent).toEqual([{ type: 'application/pdf', size: 13 }]);
    expect(documentRequest).toEqual({ source: 'alex.pdf', text: 'Platform Engineer at Contoso' });

    // The proposal waits in its own tab, which is there only now.
    await user.click(await screen.findByRole('link', { name: 'Proposals (1)' }));
    expect(await screen.findByText('Platform Engineer, Contoso')).toBeInTheDocument();
    expect(screen.getByText('Gdansk · 2019 – 2021 · Terraform · 1 bullet(s)')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Edit' })).not.toBeInTheDocument();
  });

  it('shows the reason a PDF cannot be read', async () => {
    const user = userEvent.setup();
    server.use(
      http.get('*/api/v1/profile', () => HttpResponse.json(emptyProfile)),
      http.get('*/api/v1/profile/proposals', () =>
        HttpResponse.json({
          pending: [],
          autoSaved: [],
          recentResolved: [],
          settings: { autoSaveNew: false },
        }),
      ),
      http.post('*/api/v1/profile/proposals/document-text', () =>
        HttpResponse.json(
          { title: 'No text', status: 422, code: 'document_no_text' },
          { status: 422, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    );

    await renderApp('/profile?section=import&open=pdf');
    await user.upload(
      await screen.findByLabelText('Add from a PDF (your CV or LinkedIn profile)'),
      new File(['scan'], 'scan.pdf', { type: 'application/pdf' }),
    );

    expect(await screen.findByText(/This PDF has no text to read/)).toBeInTheDocument();
  });
});
