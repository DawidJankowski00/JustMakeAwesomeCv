import { diffCv, mergeCv, TAILORED_SECTIONS } from './tailoringDiff';

const base = {
  settings: { lang: 'pl', template: 'awesome' },
  personal: { fullName: 'Jan Testowy', title: 'Programista', photo: 'data:image/png;base64,AAAA' },
  summary: 'Stare podsumowanie.',
  skills: 'Języki: C#, Python\nNarzędzia: Docker',
  experience: [
    { role: 'Developer', company: 'Acme', description: 'System.\n- Punkt A\n- Punkt B' },
    { role: 'Stażysta', company: 'Beta', description: 'Praktyki.' },
  ],
  projects: [{ name: 'App', description: 'Opis.\n- Element 1' }],
  certifications: [{ name: 'AZ-204', issuer: 'Microsoft' }],
  education: [{ degree: 'Informatyka' }],
};

const tailored = {
  ...base,
  personal: { ...base.personal, title: '.NET Developer' },
  summary: 'Nowe podsumowanie.',
  skills: 'Języki: C#\nNarzędzia: Docker',
  experience: [
    { role: 'Developer', company: 'Acme', description: 'System.\n- Punkt B\n- Punkt C' },
  ],
  projects: [
    { name: 'App', description: 'Opis.\n- Element 1' },
    { name: 'Nowy', description: 'Inny.' },
  ],
};

describe('comparing a tailored CV with its base', () => {
  it('shows what changes in each section', () => {
    const diffs = Object.fromEntries(diffCv(base, tailored).map((diff) => [diff.key, diff]));

    expect(diffs.title).toMatchObject({
      changed: true,
      before: 'Programista',
      after: '.NET Developer',
    });
    expect(diffs.summary).toMatchObject({ changed: true, before: 'Stare podsumowanie.' });
    expect(diffs.skills?.lines).toEqual([
      { text: 'Języki: C#, Python', status: 'removed' },
      { text: 'Języki: C#', status: 'added' },
      { text: 'Narzędzia: Docker', status: 'same' },
    ]);
    expect(diffs.experience?.entries).toEqual([
      {
        id: 'tailored-0',
        key: 'Developer|Acme',
        label: 'Developer — Acme',
        status: 'kept',
        lines: [
          { text: 'System.', status: 'same' },
          { text: '- Punkt A', status: 'removed' },
          { text: '- Punkt B', status: 'same' },
          { text: '- Punkt C', status: 'added' },
        ],
      },
      {
        id: 'base-1',
        key: 'Stażysta|Beta',
        label: 'Stażysta — Beta',
        status: 'removed',
        lines: [{ text: 'Praktyki.', status: 'removed' }],
      },
    ]);
    expect(diffs.projects?.entries?.map((entry) => entry.status)).toEqual(['kept', 'added']);
    expect(diffs.projects?.changed).toBe(true);
    expect(diffs.certifications?.changed).toBe(false);
    expect(diffs.experience?.reordered).toBe(false);
  });

  it('counts a different order as a change: of entries and of lines', () => {
    const reordered = {
      ...base,
      skills: 'Narzędzia: Docker\nJęzyki: C#, Python',
      experience: [...base.experience].reverse(),
    };

    const diffs = Object.fromEntries(diffCv(base, reordered).map((diff) => [diff.key, diff]));

    expect(diffs.experience).toMatchObject({ changed: true, reordered: true });
    expect(diffs.experience?.entries?.map((entry) => entry.status)).toEqual(['kept', 'kept']);
    expect(diffs.skills?.changed).toBe(true);
    expect(diffs.skills?.lines).toEqual([
      { text: 'Języki: C#, Python', status: 'removed' },
      { text: 'Narzędzia: Docker', status: 'same' },
      { text: 'Języki: C#, Python', status: 'added' },
    ]);
    expect(diffCv(base, base).some((diff) => diff.changed)).toBe(false);
  });

  it('matches entries with the same key one to one and keeps their ids unique', () => {
    const twice = { role: 'Developer', company: 'Acme', description: 'Druga rola.' };
    const before = { ...base, experience: [...base.experience, twice] };
    const after = { ...base, experience: [base.experience[0], twice, twice] };

    const entries = diffCv(before, after).find((diff) => diff.key === 'experience')?.entries ?? [];

    expect(entries.map((entry) => [entry.key, entry.status])).toEqual([
      ['Developer|Acme', 'kept'],
      ['Developer|Acme', 'kept'],
      ['Developer|Acme', 'added'],
      ['Stażysta|Beta', 'removed'],
    ]);
    expect(entries[1]?.lines).toEqual([{ text: 'Druga rola.', status: 'same' }]);
    expect(new Set(entries.map((entry) => entry.id)).size).toBe(entries.length);
  });

  it('counts repeated lines', () => {
    const before = { ...base, skills: 'C#\nC#\nDocker' };
    const after = { ...base, skills: 'C#\nDocker' };

    expect(diffCv(before, after).find((diff) => diff.key === 'skills')?.lines).toEqual([
      { text: 'C#', status: 'same' },
      { text: 'C#', status: 'removed' },
      { text: 'Docker', status: 'same' },
    ]);
  });

  it('treats everything as new without a base CV', () => {
    const diffs = diffCv(null, tailored);

    expect(diffs.find((diff) => diff.key === 'experience')?.entries?.[0]?.status).toBe('added');
    expect(diffs.find((diff) => diff.key === 'summary')).toMatchObject({
      before: '',
      after: 'Nowe podsumowanie.',
    });
  });

  it('ignores sections in an unexpected shape instead of failing', () => {
    const odd = { summary: 42, experience: 'not a list', skills: ['C#'], personal: 'x' };

    expect(() => diffCv(odd, tailored)).not.toThrow();
    expect(diffCv(odd, tailored).find((diff) => diff.key === 'experience')?.entries).toHaveLength(
      1,
    );
  });
});

describe('merging the chosen versions', () => {
  it('keeps the base version of the chosen sections and the tailored rest', () => {
    const merged = mergeCv(base, tailored, new Set(['summary', 'title', 'projects'] as const));

    expect(merged.summary).toBe('Stare podsumowanie.');
    expect(merged.personal).toEqual(base.personal);
    expect(merged.projects).toEqual(base.projects);
    expect(merged.experience).toEqual(tailored.experience);
    expect(merged.skills).toBe(tailored.skills);
    expect(merged.education).toEqual(base.education);
  });

  it('removes a section the base CV does not have and never changes the inputs', () => {
    const withoutCertificates: Record<string, unknown> = { ...base };
    delete withoutCertificates.certifications;
    const snapshot = structuredClone(tailored);

    const merged = mergeCv(withoutCertificates, tailored, new Set(['certifications'] as const));

    expect('certifications' in merged).toBe(false);
    expect(tailored).toEqual(snapshot);
  });

  it('keeps every section of the base CV, also a headline it does not have', () => {
    const noHeadline = { ...base, personal: { fullName: 'Jan Testowy' } };
    const merged = mergeCv(noHeadline, tailored, new Set(TAILORED_SECTIONS));

    expect(merged.personal).toEqual({ fullName: 'Jan Testowy', photo: base.personal.photo });
    for (const key of ['summary', 'skills', 'experience', 'projects', 'certifications']) {
      expect(merged[key]).toEqual(noHeadline[key as keyof typeof noHeadline]);
    }
  });

  it('returns the tailored CV as it is without a base CV', () => {
    expect(mergeCv(null, tailored, new Set(['summary'] as const))).toEqual(tailored);
  });
});
