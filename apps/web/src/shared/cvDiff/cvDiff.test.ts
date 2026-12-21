import i18n from '../../i18n';
import { diffCvVersions, diffLines, diffText, diffWords } from './index';

const sampleCv = {
  schemaVersion: 1,
  settings: {
    template: 'awesome',
    accent: '#2f6fed',
    font: 'inter',
    lang: 'en',
    showExample: false,
    fit: 0,
    breaks: { experience: false, projects: false },
  },
  personal: {
    fullName: 'Ada Lovelace',
    title: 'Backend Engineer',
    email: 'ada@example.com',
    phone: '+48 123 456 789',
    location: 'Warsaw',
    website: 'https://ada.dev',
    linkedin: 'linkedin.com/in/ada',
    github: 'github.com/ada',
    photo: '',
  },
  summary: 'Senior engineer focused on distributed systems.',
  experience: [
    {
      role: 'Senior Engineer',
      company: 'Software House',
      start: '2022',
      end: 'Present',
      location: 'Remote',
      description: 'Built APIs.\n- Reduced latency by 40%.\n- Mentored 4 developers.',
      tech: 'C#, .NET, PostgreSQL',
      pageBreak: false,
    },
    {
      role: 'Developer',
      company: 'Acme',
      start: '2019',
      end: '2022',
      location: 'Warsaw',
      description: 'Maintained web services.',
      tech: 'TypeScript, React',
      pageBreak: false,
    },
  ],
  education: [
    {
      degree: 'Computer Science',
      school: 'Warsaw University of Technology',
      start: '2015',
      end: '2019',
      location: 'Warsaw',
      description: 'Focus on distributed systems.',
    },
  ],
  projects: [
    {
      name: 'Budget Tracker',
      link: 'https://github.com/ada/budget',
      description: 'Tracks monthly expenses.',
      tech: 'TypeScript, SQLite',
    },
  ],
  certifications: [{ name: 'AZ-204', issuer: 'Microsoft', date: '2024' }],
  languages: [
    { name: 'Polish', level: 'Native' },
    { name: 'English', level: 'Fluent' },
  ],
  skills: 'Languages: C#, TypeScript\nTools: Docker, Git',
  interests: 'Chess, Hiking',
  extra: {
    disability: false,
    disabilityDegree: '',
    other: 'Driving licence: B',
  },
  consent: 'I agree to the processing of my personal data.',
};

describe('textDiff (shared line and word comparison)', () => {
  it('marks only the changed word inside a sentence while keeping tech tokens intact', () => {
    expect(diffWords('Built .NET APIs with Docker.', 'Built .NET APIs with Kubernetes.')).toEqual([
      { text: 'Built .NET APIs with ', status: 'same' },
      { text: 'Docker', status: 'removed' },
      { text: 'Kubernetes', status: 'added' },
      { text: '.', status: 'same' },
    ]);
  });

  it('returns only changed lines with changed words marked for a long description', () => {
    const lines = Array.from({ length: 12 }, (_, i) => `Line ${String(i + 1)}: steady work item.`);
    const before = lines.join('\n');
    const updated = [...lines];
    updated[6] = 'Line 7: outstanding work item.';
    const after = updated.join('\n');

    const changed = diffText(before, after);

    expect(changed).toHaveLength(1);
    expect(changed[0]).toEqual({
      before: 'Line 7: steady work item.',
      after: 'Line 7: outstanding work item.',
      parts: [
        { text: 'Line 7: ', status: 'same' },
        { text: 'steady', status: 'removed' },
        { text: 'outstanding', status: 'added' },
        { text: ' work item.', status: 'same' },
      ],
    });
  });

  it('diffs repeated lines cleanly', () => {
    expect(diffLines(['A', 'A', 'B'], ['A', 'B'])).toEqual([
      { text: 'A', status: 'same' },
      { text: 'A', status: 'removed' },
      { text: 'B', status: 'same' },
    ]);
  });
});

describe('diffCvVersions (field-by-field CV comparison)', () => {
  beforeEach(async () => {
    await i18n.changeLanguage('en');
  });

  it('returns an empty list for unchanged content, regardless of object key order', () => {
    const clone = structuredClone(sampleCv);
    const reorderedKeys = Object.fromEntries(
      Object.entries({
        ...clone,
        personal: Object.fromEntries(Object.entries(clone.personal).reverse()),
      }).reverse(),
    );

    expect(diffCvVersions(sampleCv, clone)).toEqual([]);
    expect(diffCvVersions(sampleCv, reorderedKeys)).toEqual([]);
  });

  it('covers every section of the schema: personal, summary, skills, interests, extra, consent, settings', () => {
    const after = structuredClone(sampleCv);
    after.personal.title = 'Principal Engineer';
    after.summary = 'Staff engineer focused on distributed systems.';
    after.skills = 'Languages: C#, TypeScript, Go\nTools: Docker, Git';
    after.interests = 'Chess, Cycling';
    after.extra.disability = true;
    after.extra.other = 'Driving licence: B\nAvailable immediately';
    after.consent = 'I hereby agree to the processing of my personal data.';
    after.settings.template = 'minimal';
    after.settings.fit = 1;
    after.settings.breaks.projects = true;

    const changes = diffCvVersions(sampleCv, after);

    expect(changes.map((c) => c.placeLabel)).toEqual([
      'Personal details, Job title',
      'Summary',
      'Skills',
      'Interests',
      'Additional information, Disability certificate',
      'Additional information, Other',
      'Consent clause',
      'Settings, Template',
      'Settings, Fit to pages',
      'Settings, Page breaks, Projects',
    ]);

    const skills = changes.find((c) => c.path.join('.') === 'skills');
    expect(skills?.lines).toHaveLength(1);
    expect(skills?.lines[0]?.parts).toEqual([
      { text: 'Languages: C#, TypeScript', status: 'same' },
      { text: ', Go', status: 'added' },
    ]);

    const disability = changes.find((c) => c.path.join('.') === 'extra.disability');
    expect(disability).toMatchObject({ kind: 'changed', before: 'No', after: 'Yes' });

    const pageBreak = changes.find((c) => c.path.join('.') === 'settings.breaks.projects');
    expect(pageBreak).toMatchObject({ kind: 'changed', before: 'No', after: 'Yes' });
  });

  it('covers education, projects, certifications, languages, and unknown fields', () => {
    const after = structuredClone(sampleCv) as Record<string, unknown>;
    (after.education as Record<string, unknown>[])[0] = {
      ...sampleCv.education[0],
      end: '2020',
    };
    (after.projects as Record<string, unknown>[])[0] = {
      ...sampleCv.projects[0],
      tech: 'TypeScript, PostgreSQL',
    };
    (after.certifications as Record<string, unknown>[])[0] = {
      ...sampleCv.certifications[0],
      date: '2025',
    };
    (after.languages as Record<string, unknown>[])[1] = {
      name: 'English',
      level: 'Advanced',
    };
    after.customNotes = 'Referred by Jane';
    (after.personal as Record<string, unknown>).twitter = '@ada';

    const changes = diffCvVersions(sampleCv, after);

    expect(changes.map((c) => c.placeLabel)).toEqual([
      'Personal details, twitter',
      'Education, Computer Science — Warsaw University of Technology, To',
      'Projects, Budget Tracker, Technologies',
      'Certificates, AZ-204 — Microsoft, Date',
      'Languages, English, Level',
      'customNotes',
    ]);
    expect(changes.find((c) => c.placeLabel === 'customNotes')).toMatchObject({
      kind: 'added',
      after: 'Referred by Jane',
    });
  });

  it('reports photo only as added, changed or removed without leaking raw image data', () => {
    const withPhotoA = structuredClone(sampleCv);
    withPhotoA.personal.photo = 'data:image/png;base64,AAAAAAAA';
    const withPhotoB = structuredClone(sampleCv);
    withPhotoB.personal.photo = 'data:image/png;base64,BBBBBBBB';

    const added = diffCvVersions(sampleCv, withPhotoA);
    expect(added).toEqual([
      {
        path: ['personal', 'photo'],
        place: ['Personal details', 'Photo'],
        placeLabel: 'Personal details, Photo',
        kind: 'added',
        after: 'Photo added',
        lines: [],
      },
    ]);

    const changed = diffCvVersions(withPhotoA, withPhotoB);
    expect(changed).toEqual([
      {
        path: ['personal', 'photo'],
        place: ['Personal details', 'Photo'],
        placeLabel: 'Personal details, Photo',
        kind: 'changed',
        after: 'Photo changed',
        lines: [],
      },
    ]);

    const removed = diffCvVersions(withPhotoA, sampleCv);
    expect(removed).toEqual([
      {
        path: ['personal', 'photo'],
        place: ['Personal details', 'Photo'],
        placeLabel: 'Personal details, Photo',
        kind: 'removed',
        before: 'Photo removed',
        lines: [],
      },
    ]);

    expect(JSON.stringify([added, changed, removed])).not.toContain('base64');
  });

  it('matches list entries so adding, removing, or moving one does not report all entries after it as changed', () => {
    const third = {
      role: 'Intern',
      company: 'Startup',
      start: '2018',
      end: '2019',
      location: 'Kraków',
      description: 'Wrote tests.',
      tech: 'Python',
      pageBreak: false,
    };

    // Added at the beginning: existing entries stay unchanged.
    const addedFirst = structuredClone(sampleCv);
    addedFirst.experience = [third, ...sampleCv.experience];
    const addChanges = diffCvVersions(sampleCv, addedFirst);
    expect(addChanges).toHaveLength(1);
    expect(addChanges[0]).toMatchObject({
      kind: 'added',
      place: ['Experience', 'Intern — Startup'],
      placeLabel: 'Experience, Intern — Startup',
    });

    // Removed from the beginning: remaining entries stay unchanged.
    const removedFirst = structuredClone(sampleCv);
    removedFirst.experience = sampleCv.experience.slice(1);
    const removeChanges = diffCvVersions(sampleCv, removedFirst);
    expect(removeChanges).toHaveLength(1);
    expect(removeChanges[0]).toMatchObject({
      kind: 'removed',
      place: ['Experience', 'Senior Engineer — Software House'],
    });

    // Moved entry: only the moved entry is reported, not the entries that kept relative order.
    const threeEntries = structuredClone(sampleCv);
    threeEntries.experience = [...sampleCv.experience, third];
    const movedLastToFirst = structuredClone(threeEntries);
    movedLastToFirst.experience = [third, ...sampleCv.experience];

    const moveChanges = diffCvVersions(threeEntries, movedLastToFirst);
    expect(moveChanges).toEqual([
      {
        path: ['experience', '0'],
        place: ['Experience', 'Intern — Startup'],
        placeLabel: 'Experience, Intern — Startup',
        kind: 'moved',
        before: 'Position 3',
        after: 'Position 1',
        lines: [],
        movedFrom: 3,
        movedTo: 1,
      },
    ]);
  });

  it('handles repeated list entries one to one', () => {
    const duplicate = { role: 'Consultant', company: 'Acme', description: 'Same role.' };
    const before = { ...sampleCv, experience: [duplicate, duplicate] };
    const afterRemovedOne = { ...sampleCv, experience: [duplicate] };
    const afterEditedSecond = {
      ...sampleCv,
      experience: [duplicate, { ...duplicate, description: 'Updated role.' }],
    };

    const removed = diffCvVersions(before, afterRemovedOne);
    expect(removed).toHaveLength(1);
    expect(removed[0]).toMatchObject({
      kind: 'removed',
      placeLabel: 'Experience, Consultant — Acme',
    });

    const edited = diffCvVersions(before, afterEditedSecond);
    expect(edited).toHaveLength(1);
    expect(edited[0]).toMatchObject({
      kind: 'changed',
      placeLabel: 'Experience, Consultant — Acme, Description',
      before: 'Same role.',
      after: 'Updated role.',
    });
  });

  it('shows only the changed line and word in a long experience description', () => {
    const longBefore = [
      'Led backend architecture for payment services.',
      '- Designed event-driven billing pipeline.',
      '- Reduced build time by 40% with caching.',
      '- Coordinated releases across 3 teams.',
      '- Maintained 99.95% uptime SLA.',
    ].join('\n');
    const longAfter = longBefore.replace('40%', '65%');

    const before = {
      ...sampleCv,
      experience: [{ role: '', company: 'Software House', description: longBefore }],
    };
    const after = {
      ...sampleCv,
      experience: [{ role: '', company: 'Software House', description: longAfter }],
    };

    const changes = diffCvVersions(before, after);
    expect(changes).toHaveLength(1);
    expect(changes[0]?.placeLabel).toBe('Experience, Software House, Description');
    expect(changes[0]?.lines).toEqual([
      {
        before: '- Reduced build time by 40% with caching.',
        after: '- Reduced build time by 65% with caching.',
        parts: [
          { text: '- Reduced build time by ', status: 'same' },
          { text: '40', status: 'removed' },
          { text: '65', status: 'added' },
          { text: '% with caching.', status: 'same' },
        ],
      },
    ]);
  });

  it('translates place names and labels into Polish', async () => {
    await i18n.changeLanguage('pl');
    const before = {
      ...sampleCv,
      experience: [{ role: '', company: 'Software House', description: 'Stary opis.' }],
    };
    const after = {
      ...sampleCv,
      personal: { ...sampleCv.personal, photo: 'data:image/png;base64,AAAA' },
      experience: [{ role: '', company: 'Software House', description: 'Nowy opis.' }],
    };

    const changes = diffCvVersions(before, after);
    expect(changes.map((c) => c.placeLabel)).toEqual([
      'Dane osobowe, Zdjęcie',
      'Doświadczenie, Software House, Opis',
    ]);
    expect(changes[0]?.after).toBe('Dodano zdjęcie');
  });
});
