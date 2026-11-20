import { readFileSync } from 'node:fs';
import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { parseOfferUrl, type OfferSource } from '../src/index';

interface Fixture {
  cases: { input: string; normalized: string; source: OfferSource; externalId: string | null }[];
  invalid: string[];
}

// The same cases as the API's OfferUrl tests (Jmac.SharedKernel.Tests).
const fixture = JSON.parse(
  readFileSync(path.resolve(process.cwd(), '../../tests/fixtures/url-normalization.json'), 'utf8'),
) as Fixture;

describe('offer URL normalization (shared cases with the API)', () => {
  it.each(fixture.cases)('$input', ({ input, normalized, source, externalId }) => {
    expect(parseOfferUrl(input)).toEqual({ normalized, source, externalId });
  });

  it.each(fixture.invalid)('rejects %j', (input) => {
    expect(parseOfferUrl(input)).toBeNull();
  });

  it('rejects missing values', () => {
    expect(parseOfferUrl(null)).toBeNull();
    expect(parseOfferUrl(undefined)).toBeNull();
  });

  it('keeps malformed escapes in query keys instead of failing', () => {
    expect(parseOfferUrl('https://example.com/job?%E0%A4%A=1')?.normalized).toBe(
      'https://example.com/job?%e0%a4%a=1',
    );
  });
});
