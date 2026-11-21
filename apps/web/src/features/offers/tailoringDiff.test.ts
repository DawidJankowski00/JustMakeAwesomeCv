import { diffCv, mergeCv } from './tailoringDiff';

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
      { text: 'Języki: C#', status: 'added' },
      { text: 'Narzędzia: Docker', status: 'same' },
      { text: 'Języki: C#, Python', status: 'removed' },
    ]);
    expect(diffs.experience?.entries).toEqual([
      {
        key: 'Developer|Acme',
        label: 'Developer — Acme',
        status: 'kept',
        lines: [
          { text: 'System.', status: 'same' },
          { text: '- Punkt B', status: 'same' },
          { text: '- Punkt C', status: 'added' },
          { text: '- Punkt A', status: 'removed' },
        ],
      },
      {
        key: 'Stażysta|Beta',
        label: 'Stażysta — Beta',
        status: 'removed',
        lines: [{ text: 'Praktyki.', status: 'removed' }],
      },
    ]);
    expect(diffs.projects?.entries?.map((entry) => entry.status)).toEqual(['kept', 'added']);
    expect(diffs.projects?.changed).toBe(true);
    expect(diffs.certifications?.changed).toBe(false);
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

  it('returns the tailored CV as it is without a base CV', () => {
    expect(mergeCv(null, tailored, new Set(['summary'] as const))).toEqual(tailored);
  });
});
