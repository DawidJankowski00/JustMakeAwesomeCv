import { describe, expect, it, vi } from 'vitest';
import { buttonLabel, renderButton } from '../src/content/button';
import type { SavedOffer } from '../src/shared/messages';

const saved: SavedOffer = {
  id: 'offer-1',
  title: 'Senior .NET Developer',
  company: 'Acme',
  stage: 'TechnicalInterview',
  appliedAt: '2026-10-12T09:00:00.000Z',
};

describe('page button', () => {
  it.each([
    [{ kind: 'new' } as const, 'en', 'Save to JustMakeAwsomeCv'],
    [{ kind: 'unknown' } as const, 'en', 'Save to JustMakeAwsomeCv'],
    [{ kind: 'signedOut' } as const, 'en', 'Sign in to save'],
    [{ kind: 'outdated' } as const, 'en', 'Refresh the page'],
    [{ kind: 'outdated' } as const, 'pl', 'Odśwież stronę'],
    [{ kind: 'saved', offer: saved } as const, 'en', '✓ Saved · Technical interview · 12/10/2026'],
    [
      { kind: 'saved', offer: saved } as const,
      'pl',
      '✓ Zapisano · Rozmowa techniczna · 12.10.2026',
    ],
    [
      { kind: 'saved', offer: { ...saved, stage: 'Saved', appliedAt: null } } as const,
      'en',
      '✓ Saved · Saved',
    ],
  ])('labels %j in %s', (state, language, label) => {
    expect(buttonLabel(state, language as 'en' | 'pl')).toBe(label);
  });

  it('renders a button and a hint, and reports clicks', () => {
    const root = document.createElement('div');
    const onClick = vi.fn();

    renderButton(root, {
      state: { kind: 'new' },
      language: 'en',
      floating: true,
      hint: 'Open the side panel.',
      onClick,
    });
    root.querySelector('button')?.click();

    expect(root.querySelector('.jmac')?.classList.contains('floating')).toBe(true);
    expect(root.querySelector('[role="status"]')?.textContent).toBe('Open the side panel.');
    expect(onClick).toHaveBeenCalledOnce();
  });
});
