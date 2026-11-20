import { afterEach, describe, expect, it, vi } from 'vitest';
import * as adapters from '@jmac/job-adapters';
import { extractOffer } from '../src/content/controller';

vi.mock('@jmac/job-adapters', { spy: true });

describe('reading the page on request', () => {
  afterEach(() => {
    window.history.replaceState({}, '', '/');
  });

  it('opens the form with the URL alone when the adapter fails on the page', () => {
    window.history.replaceState({}, '', '/job-offer/acme-dotnet');
    vi.mocked(adapters.readOffer).mockImplementation(() => {
      throw new TypeError('Layout changed');
    });

    expect(extractOffer()).toEqual({ url: window.location.href, offer: null });
  });
});
