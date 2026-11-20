// @vitest-environment happy-dom
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { describe, expect, it, vi } from 'vitest';
import { findAdapter, readOffer, type RawOffer } from '../src/index';
import { htmlToText } from '../src/text';

/** A fixture page parsed like the browser does (its scripts never run). */
function page(fixture: string, href: string) {
  const html = readFileSync(path.resolve(process.cwd(), 'fixtures', fixture), 'utf8');
  const doc = new DOMParser().parseFromString(html, 'text/html');
  return { doc, url: new URL(href) };
}

function read(fixture: string, href: string): RawOffer {
  const { doc, url } = page(fixture, href);
  const offer = readOffer(doc, url);
  if (!offer) {
    throw new Error(`${fixture} was not recognized as an offer page`);
  }

  return offer;
}

/** Nothing in the offer may contain these (people's names on the page). */
function expectNoneOf(offer: RawOffer, names: string[]) {
  const json = JSON.stringify(offer);
  for (const name of names) {
    expect(json).not.toContain(name);
  }
}

describe('JustJoinIT', () => {
  const href =
    'https://justjoin.it/job-offer/acme-software-senior-net-developer-krakow-net?utm_source=newsletter';

  it('reads structured data, the tech stack and the salary of the offer header', () => {
    const offer = read('justjoinit/offer-hybrid-salary.html', href);

    expect(offer).toMatchObject({
      url: 'https://justjoin.it/job-offer/acme-software-senior-net-developer-krakow-net',
      source: 'JustJoinIt',
      externalId: 'acme-software-senior-net-developer-krakow-net',
      title: 'Senior .NET Developer',
      company: 'Acme Software',
      location: 'Kraków',
      workMode: 'Hybrid',
      salary: [{ min: 18000, max: 24000, currency: 'PLN', period: 'Month' }],
      skills: [
        { name: '.NET', level: 'advanced' },
        { name: 'C#', level: 'advanced' },
        { name: 'Azure', level: 'regular' },
        { name: 'Kafka', level: 'nice to have' },
      ],
    });
    expect(offer.descriptionText).toBe(
      'We build a payments platform.\n- Design APIs\n- Review code',
    );
    expect(offer.salary).toEqual([{ min: 18000, max: 24000, currency: 'PLN', period: 'Month' }]);
    expect(offer.confidence).toMatchObject({ title: 0.95, salary: 0.8, skills: 0.8 });
    // The salary of a similar offer next to it is not taken.
    expect(JSON.stringify(offer)).not.toContain('30000');
  });

  it('reads remote offers without a salary, in Polish', () => {
    const offer = read(
      'justjoinit/offer-remote-undisclosed.html',
      'https://justjoin.it/job-offer/globex-python-developer-remote',
    );

    expect(offer).toMatchObject({
      title: 'Python Developer',
      company: 'Globex',
      location: 'Warszawa, Gdańsk',
      workMode: 'Remote',
      salary: [],
      skills: [
        { name: 'Python', level: 'zaawansowany' },
        { name: 'SQL', level: 'średniozaawansowany' },
      ],
    });
  });

  it('ignores pages that are not an offer', () => {
    const { doc } = page('justjoinit/offer-hybrid-salary.html', href);
    expect(readOffer(doc, new URL('https://justjoin.it/job-offers/all-locations/net'))).toBeNull();
  });
});

describe('theprotocol.it', () => {
  it('reads the salary from structured data and its period from the page', () => {
    const offer = read(
      'theprotocol/offer-with-jsonld.html',
      'https://theprotocol.it/szczegoly/praca/senior-manual-tester-warszawa,oferta,01000000-5c5c-423f-b664-08df30f9c7b2?s=1&searchId=abc',
    );

    expect(offer).toMatchObject({
      source: 'TheProtocol',
      externalId: '01000000-5c5c-423f-b664-08df30f9c7b2',
      title: 'Senior Manual Tester',
      company: 'Initech Polska Sp. z o.o.',
      location: 'Warszawa',
      workMode: 'Hybrid',
      salary: [{ min: 15000, max: 21000, currency: 'PLN', period: 'Month' }],
      skills: [{ name: 'Jira' }, { name: 'Postman' }, { name: 'SQL' }],
    });
    expect(offer.url).not.toContain('searchId');
    expect(offer.descriptionText).toContain('Testujesz system bankowy.');
  });

  it('falls back to the page markup and its main text without structured data', () => {
    const offer = read(
      'theprotocol/offer-without-jsonld.html',
      'https://theprotocol.it/szczegoly/praca/mlodszy-programista,oferta,01000000-0234-0966-69f6-08df333da7a7',
    );

    expect(offer).toMatchObject({
      title: 'Młodszy programista / Młodsza programistka',
      company: 'Hooli',
      workMode: 'OnSite',
      salary: [{ min: 7000, max: 9000, currency: 'PLN', period: 'Month', gross: true }],
    });
    expect(offer.descriptionText).toContain('Będziesz rozwijać aplikację webową');
    expect(offer.confidence.description).toBe(0.5);
  });
});

describe('OLX', () => {
  it('reads the offer but never the advertiser', () => {
    const offer = read(
      'olx/offer-with-jsonld.html',
      'https://www.olx.pl/oferta/praca/specjalista-ds-raportowania-CID4-ID1abc2D.html?search_reason=search%7Cpromoted',
    );

    expect(offer).toMatchObject({
      source: 'Olx',
      externalId: '1ABC2D',
      title: 'Specjalista ds. raportowania',
      company: 'Vandelay Industries',
      location: 'Poznań',
      salary: [{ min: 6500, max: 8000, currency: 'PLN', period: 'Month' }],
    });
    expect(offer.descriptionText).toBe(
      'Przygotowujesz raporty sprzedażowe.\nAutomatyzujesz arkusze.',
    );
    expectNoneOf(offer, ['Jan Testowy-Kowalczyk', 'Online wczoraj']);
  });

  it('keeps a private advertiser out of the fallback description', () => {
    const offer = read(
      'olx/offer-private-advertiser.html',
      'https://www.olx.pl/oferta/praca/pomoc-przy-stronie-CID4-IDzz99.html',
    );

    expect(offer).toMatchObject({
      title: 'Pomoc przy stronie internetowej',
      workMode: 'Remote',
      salary: [{ min: 40, max: 60, currency: 'PLN', period: 'Hour' }],
    });
    expect(offer.company).toBeUndefined();
    expect(offer.descriptionText).toContain('rozbudować sklep internetowy');
    expectNoneOf(offer, ['Maria Przykładowa-Nowicka', 'Wszystkie ogłoszenia Marii']);
  });

  it('reads a long description with its paragraphs from an ad without structured data', () => {
    const offer = read(
      'olx/offer-long-description.html',
      'https://www.olx.pl/d/oferta/programista-python-praca-zdalna-CID4-ID1abcD2.html',
    );

    expect(offer).toMatchObject({
      source: 'Olx',
      externalId: '1ABCD2',
      title: 'Programista Python - praca zdalna',
      workMode: 'Remote',
    });
    expect(offer.salary).toEqual([
      { min: 12000, max: 15000, currency: 'PLN', period: 'Month', gross: false },
    ]);
    expect(offer.descriptionText.length).toBeGreaterThan(300);
    expect(offer.descriptionText).toContain('\n- Python 3.12 i FastAPI\n');
    expect(offer.descriptionText).toMatch(/budżet szkoleniowy i sprzęt do wyboru\.$/);
  });

  it('handles job ads under the generic ad URLs (category CID4)', () => {
    expect(
      findAdapter(
        new URL('https://www.olx.pl/d/oferta/programista-python-praca-zdalna-CID4-ID1abcD2.html'),
      )?.id,
    ).toBe('olx');
  });

  it('only handles job offers', () => {
    expect(
      findAdapter(new URL('https://www.olx.pl/d/oferta/rower-CID767-ID123.html')),
    ).toBeUndefined();
  });
});

describe('praca.pl', () => {
  it('reads structured data and the salary shown on the page', () => {
    const offer = read('pracapl/offer.html', 'https://www.praca.pl/programista-java_11635291.html');

    expect(offer).toMatchObject({
      source: 'PracaPl',
      externalId: '11635291',
      title: 'Programista Java',
      company: 'Umbrella Systems',
      location: 'Wrocław',
      workMode: 'Hybrid',
      salary: [{ min: 12000, max: 16000, currency: 'PLN', period: 'Month', gross: true }],
    });
    expect(offer.descriptionText).toBe('Rozwijasz system rezerwacji.\n- Java 21\n- Spring Boot');
  });

  it('ignores listings', () => {
    const { doc } = page('pracapl/offer.html', 'https://www.praca.pl/');
    expect(
      readOffer(doc, new URL('https://www.praca.pl/oferty-pracy_informatyka.html')),
    ).toBeNull();
  });
});

describe('LinkedIn (ADR-0011)', () => {
  const people = [
    'Ewa Przykładowa-Recruiter',
    'Piotr Wymyślony-Rekruter',
    'Adam Przykładowy',
    'Beata Testowa',
    'linkedin.com/in/',
  ];

  it('reads the public job page with a canonical URL and no people', () => {
    const offer = read(
      'linkedin/view-signed-out.html',
      'https://www.linkedin.com/jobs/view/senior-backend-engineer-at-acme-corp-4012345678/?trk=public_jobs',
    );

    expect(offer).toMatchObject({
      url: 'https://linkedin.com/jobs/view/4012345678',
      source: 'LinkedIn',
      externalId: '4012345678',
      title: 'Senior Backend Engineer',
      company: 'Acme Corp',
      location: 'Warsaw',
      workMode: 'Remote',
      salary: [{ min: 25000, max: 32000, currency: 'PLN', period: 'Month' }],
    });
    // The description in LinkedIn's structured data is escaped HTML: it ends up as plain text.
    expect(offer.descriptionText).toBe('Build event-driven services.');
    expectNoneOf(offer, people);
  });

  it('reads the job open in the search details pane, not the list or the hiring team', () => {
    const offer = read(
      'linkedin/search-signed-in.html',
      'https://www.linkedin.com/jobs/search/?currentJobId=4098765432&keywords=dotnet&origin=JOBS_HOME',
    );

    expect(offer).toMatchObject({
      url: 'https://linkedin.com/jobs/view/4098765432',
      externalId: '4098765432',
      title: '.NET Developer',
      company: 'Initech',
      location: 'Kraków, Małopolskie, Poland',
      workMode: 'Hybrid',
      salary: [],
    });
    expect(offer.descriptionText).toBe(
      'We are looking for a .NET developer to build internal tools.\n- C# and ASP.NET Core\n- SQL Server',
    );
    expectNoneOf(offer, [...people, 'Frontend Developer', 'applicants', 'Your profile matches']);
  });

  it('ignores a job ID on pages that are not jobs (profiles, companies)', () => {
    const { doc } = page('linkedin/search-signed-in.html', 'https://www.linkedin.com/in/someone/');
    for (const href of [
      'https://www.linkedin.com/in/jan-przykladowy/?currentJobId=4098765432',
      'https://www.linkedin.com/company/initech/?currentJobId=4098765432',
    ]) {
      expect(readOffer(doc, new URL(href))).toBeNull();
    }
  });

  it('does nothing outside a job', () => {
    const { doc } = page('linkedin/search-signed-in.html', 'https://www.linkedin.com/feed/');
    expect(readOffer(doc, new URL('https://www.linkedin.com/feed/'))).toBeNull();
    expect(
      readOffer(doc, new URL('https://www.linkedin.com/jobs/search/?keywords=dotnet')),
    ).toBeNull();
  });

  it('leaves the page as it was', () => {
    const { doc, url } = page(
      'linkedin/search-signed-in.html',
      'https://www.linkedin.com/jobs/view/4098765432/',
    );
    const before = doc.documentElement.outerHTML;

    readOffer(doc, url);

    expect(doc.documentElement.outerHTML).toBe(before);
  });

  it('only reads the page it is given: no network requests', () => {
    const calls: unknown[] = [];
    const original = globalThis.fetch;
    globalThis.fetch = (...args: Parameters<typeof fetch>) => {
      calls.push(args);
      return Promise.reject(new Error('no network'));
    };
    try {
      read('linkedin/search-signed-in.html', 'https://www.linkedin.com/jobs/view/4098765432/');
    } finally {
      globalThis.fetch = original;
    }

    expect(calls).toEqual([]);
  });
});

describe('reading HTML from structured data', () => {
  it('never moves the HTML into the page, so nothing in it loads or runs', () => {
    const { doc } = page(
      'pracapl/offer.html',
      'https://www.praca.pl/programista-java_11635291.html',
    );
    const created = vi.spyOn(doc, 'createElement');
    const adopted = vi.spyOn(doc, 'adoptNode');
    const imported = vi.spyOn(doc, 'importNode');

    const text = htmlToText(
      '<p>Opis</p><img src="https://tracker.example/pixel.png" onerror="window.hacked = true">',
      doc,
    );

    expect(text).toBe('Opis');
    expect(created.mock.calls.map(([tag]) => tag)).toEqual(['template']);
    expect(adopted).not.toHaveBeenCalled();
    expect(imported).not.toHaveBeenCalled();
    expect(doc.querySelector('img[src*="tracker"]')).toBeNull();
    expect((window as Window & { hacked?: boolean }).hacked).toBeUndefined();
  });
});
