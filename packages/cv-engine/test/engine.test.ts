import { readFileSync } from 'node:fs';
import path from 'node:path';
import { describe, expect, it } from 'vitest';
import {
  avatar,
  createTranslator,
  emptyState,
  exampleData,
  fileBaseName,
  hasContent,
  listTemplates,
  loadSample,
  mergeList,
  mergeSkills,
  mergeState,
  pageWord,
  parseCvDocument,
  renderCv,
  renderMaster,
  sanitizePhoto,
  stacks,
  toDocument,
  type Language,
} from '../src/index';

const fixture = (name: string) =>
  readFileSync(path.resolve(process.cwd(), '../../tests/fixtures/cvmaker', name), 'utf8');

// Every template rendered in jsdom: a few hundred milliseconds alone, but several seconds on a busy CI runner (the
// workspace's tasks run side by side), so these tests get more time than vitest's default 5 s.
describe('templates', { timeout: 30_000 }, () => {
  const { t } = createTranslator('en');

  it('provides the 41 CVMaker templates with metadata', () => {
    const templates = listTemplates(t);

    expect(templates).toHaveLength(41);
    expect(templates[0]?.id).toBe('awesome');
    for (const { template } of templates) {
      expect(template.label).not.toBe('');
      expect(template.thumb).toContain('<i');
    }
  });

  it.each(['en', 'pl'] as Language[])('renders every template with sample data in %s', (lang) => {
    const translator = createTranslator(lang);
    for (const { id } of listTemplates(translator.t)) {
      const data = exampleData({ ...emptyState(lang).settings, template: id }, translator.t);
      const master = renderMaster(document, data, translator.t);

      expect(master.className).toContain(`tpl-${id}`);
      expect(master.innerHTML).toContain(data.personal.fullName.split(' ')[0]);
      expect(master.querySelectorAll('section.sec').length).toBeGreaterThan(3);
    }
  });

  it('escapes user input in every template', () => {
    for (const { id } of listTemplates(t)) {
      const data = emptyState('en');
      data.settings.template = id;
      data.personal.fullName = 'Eve <img src=x onerror=alert(1)>';
      data.summary = '<script>alert(1)</script>';
      data.experience = [
        { role: '"><svg onload=alert(1)>', company: 'Acme', description: '- <b>bold</b>' },
      ];

      const master = renderMaster(document, data, t);

      expect(master.querySelector('script, img[src="x"], svg[onload], b')).toBeNull();
      expect(master.textContent).toContain('<script>alert(1)</script>');
    }
  });

  it('never renders script links in any template', () => {
    for (const { id } of listTemplates(t)) {
      const data = emptyState('en');
      data.settings.template = id;
      data.personal.website = 'javascript:alert(1)';
      data.personal.linkedin = 'JavaScript:alert(1)';
      data.personal.github = ' javascript:alert(1)';
      data.projects = [{ name: 'P', link: 'javascript:alert(1)' }];

      const master = renderMaster(document, data, t);

      for (const link of master.querySelectorAll('a')) {
        expect(link.getAttribute('href')).toMatch(/^https?:\/\//);
      }
    }
  });

  it('uses only known fonts and hex accents in the rendered CSS', () => {
    const data = emptyState('en');
    data.settings.font = 'inter is-cont';
    data.settings.accent = 'url(https://evil.example/x.png)';

    const master = renderMaster(document, data, t);

    expect(master.className).toBe('cv tpl-awesome font-inter');
    expect(master.style.getPropertyValue('--accent')).toBe('#2f6fed');
  });

  it('drops photos that are not image data URLs', () => {
    const data = emptyState('en');
    data.settings.template = 'awesome';
    data.personal.photo = "x') ; } </style><script>alert(1)</script>";

    const master = renderMaster(document, data, t);

    expect(master.innerHTML).not.toContain('alert(1)');
  });

  it('paginates and mounts sheets', () => {
    const container = document.createElement('div');
    document.body.appendChild(container);

    const result = renderCv(container, exampleData(emptyState('en').settings, t), t);

    expect(result.count).toBeGreaterThanOrEqual(1);
    expect(container.querySelectorAll('.sheet').length).toBe(result.count);
    expect(container.querySelector('.sheet .cv')).not.toBeNull();
  });
});

describe('model', () => {
  it('merges imported data like CVMaker', () => {
    const merged = mergeState(emptyState('en'), {
      settings: { template: 'ats', lang: 'xx' },
      personal: { fullName: 'Jane' },
      experience: 'not a list',
      projects: [{ name: 'A' }, 'junk'],
      custom: 42,
    });

    expect(merged.settings.template).toBe('ats');
    expect(merged.settings.accent).toBe('#2f6fed');
    expect(merged.settings.lang).toBe('en');
    expect(merged.personal.fullName).toBe('Jane');
    expect(merged.personal.email).toBe('');
    expect(merged.experience).toEqual([]);
    expect(merged.projects).toEqual([{ name: 'A' }]);
    expect((merged as unknown as Record<string, unknown>).custom).toBe(42);
  });

  it('replaces values of the wrong type with defaults', () => {
    const merged = mergeState(emptyState('pl'), {
      settings: {
        accent: null,
        font: 'inter is-cont',
        template: 7,
        fit: '5',
        showExample: 'yes',
        breaks: JSON.parse(
          '{"skills": true, "summary": "yes", "__proto__": {"polluted": true}}',
        ) as unknown,
      },
      personal: { fullName: null, title: 42, email: 'a@b.c' },
      extra: { disability: 'yes', disabilityDegree: null, other: ['x'] },
      summary: null,
      skills: { a: 1 },
      experience: [{ role: 'Dev', description: 5, tech: null, pageBreak: true }],
    });

    expect(merged.settings).toEqual({ ...emptyState('pl').settings, breaks: { skills: true } });
    expect(merged.personal).toEqual({ ...emptyState('pl').personal, email: 'a@b.c' });
    expect(merged.extra).toEqual(emptyState('pl').extra);
    expect(merged.summary).toBe('');
    expect(merged.skills).toBe('');
    expect(merged.experience).toEqual([{ role: 'Dev', pageBreak: true }]);
    expect(({} as Record<string, unknown>).polluted).toBeUndefined();
    expect(hasContent(merged)).toBe(true);
  });

  it('accepts only hex accents, known fonts and fit values 0–2', () => {
    const merged = mergeState(emptyState('en'), {
      settings: { accent: '#ABCDEF', font: 'playfair', fit: '2' },
    });

    expect(merged.settings.accent).toBe('#ABCDEF');
    expect(merged.settings.font).toBe('playfair');
    expect(merged.settings.fit).toBe(2);
    expect(mergeState(emptyState('en'), { settings: { accent: 'url(x)' } }).settings.accent).toBe(
      '#2f6fed',
    );
  });

  it('keeps settings and photo when loading the sample', () => {
    const { t } = createTranslator('pl');
    const state = emptyState('pl');
    state.settings.template = 'terminal';
    state.personal.photo = avatar('A B', '#000');

    const sample = loadSample(state, t);

    expect(sample.personal.fullName).toBe('Katarzyna Nowak');
    expect(sample.settings.template).toBe('terminal');
    expect(sample.personal.photo).toBe(state.personal.photo);
    expect(sample.consent).toContain('Wyrażam zgodę');
  });

  it('accepts only image data URLs as photos', () => {
    expect(sanitizePhoto('data:image/jpeg;base64,/9j/4AAQSk==')).toBe(
      'data:image/jpeg;base64,/9j/4AAQSk==',
    );
    expect(sanitizePhoto(avatar('Jan Kowalski', '#2f6fed'))).not.toBe('');
    expect(sanitizePhoto('https://example.com/a.png')).toBe('');
    expect(sanitizePhoto("data:image/png;base64,AAA'),url(x")).toBe('');
    expect(sanitizePhoto(42)).toBe('');
  });

  it('merges stack presets into grouped skills without duplicates', () => {
    const { t } = createTranslator('en');
    const preset = stacks.find((stack) => stack.id === 'dotnet');

    const merged = mergeSkills('Languages: C#, Rust\nGit, Docker', preset?.groups ?? {}, t);

    expect(merged.split('\n')[0]).toBe('Languages: C#, Rust, SQL');
    expect(merged).toContain('Backend: ASP.NET Core');
    expect(merged.split('\n').at(-1)).toBe('Other: Git, Docker');
    expect(mergeList('React, vue', 'Vue, Svelte')).toBe('React, vue, Svelte');
  });

  it('builds export file names', () => {
    const state = emptyState('pl');
    expect(fileBaseName(state)).toBe('my_CV');
    state.personal.fullName = ' Łucja  Żółć-Nowak! ';
    expect(fileBaseName(state)).toBe('Łucja_Żółć-Nowak_CV');
  });
});

describe('import', () => {
  it('imports a CVMaker file unchanged and adds the schema version on export', () => {
    const result = parseCvDocument(fixture('sample-pl.json'), 'en');

    expect(result.ok).toBe(true);
    if (!result.ok) {
      return;
    }

    expect(result.state.settings.lang).toBe('pl');
    expect(result.state.experience).toHaveLength(2);
    expect(result.state.personal.fullName).toBe('Jan Testowy');
    expect(toDocument(result.state).schemaVersion).toBe(1);
  });

  it.each([
    ['not json', 'invalid_json'],
    ['{"experience": "x"}', 'invalid_structure'],
    ['{"schemaVersion": 99}', 'invalid_structure'],
    [JSON.stringify({ experience: Array.from({ length: 101 }, () => ({})) }), 'invalid_structure'],
  ])('rejects %s', (json, error) => {
    expect(parseCvDocument(json, 'en')).toEqual({ ok: false, error });
  });

  it('imports files with nulls and hostile settings as a usable state', () => {
    const result = parseCvDocument(
      JSON.stringify({
        personal: { fullName: null },
        settings: {
          breaks: null,
          accent: 'url(https://evil.example/x.png)',
          font: 'inter extra-class',
          template: 'constructor',
        },
      }),
      'en',
    );

    expect(result.ok).toBe(true);
    if (!result.ok) {
      return;
    }

    expect(result.state.personal.fullName).toBe('');
    expect(result.state.settings.breaks).toEqual({});
    expect(result.state.settings.accent).toBe('#2f6fed');
    expect(result.state.settings.font).toBe('inter');
    expect(hasContent(result.state)).toBe(false);

    const master = renderMaster(document, result.state, createTranslator('en').t);
    expect(master.className).toBe('cv tpl-awesome font-inter');
  });
});

describe('i18n', () => {
  it('falls back to English, then to the given fallback, then to the key', () => {
    const { t, tf } = createTranslator('pl');

    expect(t('btn.pdf')).toBe('Pobierz PDF');
    expect(t('tpl.awesome.label', 'Awesome')).toBe('Awesome');
    expect(t('no.such.key')).toBe('no.such.key');
    expect(tf('fit.scaled', { p: 90 })).toContain('90');
  });

  it('uses Polish plural forms', () => {
    const { t } = createTranslator('pl');

    expect([1, 2, 5, 12, 22].map((n) => pageWord(n, t))).toEqual([
      'strona',
      'strony',
      'stron',
      'stron',
      'strony',
    ]);
  });
});
