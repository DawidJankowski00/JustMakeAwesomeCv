import type { StageId } from './messages';

export type Language = 'en' | 'pl';

const en = {
  'button.save': 'Save to JustMakeAwsomeCv',
  'button.saved': '✓ Saved · {stage} · {date}',
  'button.savedNoDate': '✓ Saved · {stage}',
  'button.signIn': 'Sign in to save',
  'button.openSaved': 'Open the saved offer in JustMakeAwsomeCv',
  'button.panelBlocked': 'Open the JustMakeAwsomeCv side panel from the browser toolbar.',
  'stage.Saved': 'Saved',
  'stage.Applied': 'Applied',
  'stage.HrContact': 'HR contact',
  'stage.RecruitmentTask': 'Recruitment task',
  'stage.TechnicalInterview': 'Technical interview',
  'stage.FinalStage': 'Final stage',
  'stage.JobOffer': 'Job offer',
  'stage.Rejected': 'Rejected',
  'stage.Withdrawn': 'Withdrawn',
  'menu.save': 'Save job offer to JustMakeAwsomeCv',
  'panel.title': 'Save offer',
  'panel.empty':
    'Open a job offer on JustJoinIT, theprotocol.it, OLX, praca.pl or LinkedIn and click “Save to JustMakeAwsomeCv”.',
  'panel.unreadable':
    'This page could not be read automatically. Fill in the fields and paste the description.',
  'panel.checkFields':
    'The fields were read from the page. Check them before saving; nothing is sent until you click Save.',
  'field.url': 'Offer link',
  'field.title': 'Job title',
  'field.company': 'Company',
  'field.location': 'Location',
  'field.workMode': 'Work mode',
  'workMode.Unknown': 'Not specified',
  'workMode.Remote': 'Remote',
  'workMode.Hybrid': 'Hybrid',
  'workMode.OnSite': 'On site',
  'field.salary': 'Salary',
  'field.salaryMin': 'From',
  'field.salaryMax': 'To',
  'field.currency': 'Currency',
  'field.period': 'Per',
  'period.Hour': 'hour',
  'period.Day': 'day',
  'period.Month': 'month',
  'period.Year': 'year',
  'field.gross': 'Gross or net',
  'salary.gross': 'Gross',
  'salary.net': 'Net',
  'field.skills': 'Technologies (added to the description)',
  'field.description': 'Description',
  'field.applyUrl': 'Application link',
  'field.stage': 'Stage',
  'field.cvLanguage': 'CV language',
  'cvLanguage.none': 'Not chosen',
  'cvLanguage.pl': 'Polish',
  'cvLanguage.en': 'English',
  'field.notes': 'Note',
  'validation.required': 'Required.',
  'validation.salaryRange': 'The lower amount is above the upper one.',
  'validation.url': 'Enter an http(s) link.',
  'validation.amount': 'Enter a number.',
  'description.skills': 'Tech stack: {skills}',
  'action.save': 'Save',
  'action.saving': 'Saving…',
  'action.openOffer': 'Open in JustMakeAwsomeCv',
  'result.saved': 'Saved.',
  'result.queued':
    'The server cannot be reached. The offer is waiting and will be sent automatically.',
  'result.duplicate': 'This offer is already saved.',
  'result.invalid': 'The server rejected some fields. Check them and try again.',
  'result.signedOut': 'Your session has ended. Sign in and save again.',
  'result.error': 'Saving failed (code: {code}).',
  'signIn.title': 'Sign in',
  'signIn.intro': 'Sign in to save offers to your JustMakeAwsomeCv account.',
  'signIn.devHint':
    'Development sign-in: the local API issues a token for any e-mail address. Use it only with a local API.',
  'signIn.email': 'E-mail',
  'signIn.name': 'Name (optional)',
  'signIn.submit': 'Sign in',
  'signIn.busy': 'Signing in…',
  'signIn.failed': 'Sign-in failed (code: {code}).',
  'account.signedInAs': 'Signed in as {name}',
  'account.signOut': 'Sign out',
  'popup.queue': 'Offers waiting to be sent: {count}',
  'popup.retry': 'Send now',
  'popup.failed': 'Not saved: {title}, {company} ({error})',
  'popup.discard': 'Discard',
  'popup.recent': 'Recently saved',
  'popup.noRecent': 'Nothing saved from this browser yet.',
  'popup.openApp': 'Open JustMakeAwsomeCv',
  'popup.shortcut': 'On an offer page: Alt+Shift+S or the right-click menu.',
  'popup.settings': 'Settings',
  'options.title': 'JustMakeAwsomeCv settings',
  'options.language': 'Language',
  'options.defaultStage': 'Stage of saved offers',
  'options.cvLanguage': 'CV language of saved offers',
  'options.saved': 'Settings saved.',
  'options.privacy':
    'The extension reads an offer only when you ask to save it, and only on the supported portals. On LinkedIn it reads just the job you have open and sends nothing to LinkedIn.',
} as const;

export type MessageKey = keyof typeof en;

const pl: Record<MessageKey, string> = {
  'button.save': 'Zapisz w JustMakeAwsomeCv',
  'button.saved': '✓ Zapisano · {stage} · {date}',
  'button.savedNoDate': '✓ Zapisano · {stage}',
  'button.signIn': 'Zaloguj się, aby zapisać',
  'button.openSaved': 'Otwórz zapisaną ofertę w JustMakeAwsomeCv',
  'button.panelBlocked': 'Otwórz panel boczny JustMakeAwsomeCv z paska narzędzi przeglądarki.',
  'stage.Saved': 'Zapisana',
  'stage.Applied': 'Złożona',
  'stage.HrContact': 'Kontakt HR',
  'stage.RecruitmentTask': 'Zadanie rekrutacyjne',
  'stage.TechnicalInterview': 'Rozmowa techniczna',
  'stage.FinalStage': 'Etap końcowy',
  'stage.JobOffer': 'Oferta pracy',
  'stage.Rejected': 'Odrzucona',
  'stage.Withdrawn': 'Rezygnacja',
  'menu.save': 'Zapisz ofertę pracy w JustMakeAwsomeCv',
  'panel.title': 'Zapisz ofertę',
  'panel.empty':
    'Otwórz ofertę pracy na JustJoinIT, theprotocol.it, OLX, praca.pl lub LinkedIn i kliknij „Zapisz w JustMakeAwsomeCv”.',
  'panel.unreadable':
    'Nie udało się automatycznie odczytać tej strony. Uzupełnij pola i wklej opis.',
  'panel.checkFields':
    'Pola odczytano ze strony. Sprawdź je przed zapisem; nic nie zostanie wysłane, dopóki nie klikniesz Zapisz.',
  'field.url': 'Link do oferty',
  'field.title': 'Stanowisko',
  'field.company': 'Firma',
  'field.location': 'Lokalizacja',
  'field.workMode': 'Tryb pracy',
  'workMode.Unknown': 'Nie podano',
  'workMode.Remote': 'Zdalnie',
  'workMode.Hybrid': 'Hybrydowo',
  'workMode.OnSite': 'Stacjonarnie',
  'field.salary': 'Wynagrodzenie',
  'field.salaryMin': 'Od',
  'field.salaryMax': 'Do',
  'field.currency': 'Waluta',
  'field.period': 'Za',
  'period.Hour': 'godzinę',
  'period.Day': 'dzień',
  'period.Month': 'miesiąc',
  'period.Year': 'rok',
  'field.gross': 'Brutto czy netto',
  'salary.gross': 'Brutto',
  'salary.net': 'Netto',
  'field.skills': 'Technologie (dopisywane do opisu)',
  'field.description': 'Opis',
  'field.applyUrl': 'Link do aplikowania',
  'field.stage': 'Etap',
  'field.cvLanguage': 'Język CV',
  'cvLanguage.none': 'Nie wybrano',
  'cvLanguage.pl': 'Polski',
  'cvLanguage.en': 'Angielski',
  'field.notes': 'Notatka',
  'validation.required': 'Pole wymagane.',
  'validation.salaryRange': 'Dolna kwota jest wyższa niż górna.',
  'validation.url': 'Podaj link http(s).',
  'validation.amount': 'Podaj liczbę.',
  'description.skills': 'Technologie: {skills}',
  'action.save': 'Zapisz',
  'action.saving': 'Zapisywanie…',
  'action.openOffer': 'Otwórz w JustMakeAwsomeCv',
  'result.saved': 'Zapisano.',
  'result.queued': 'Brak połączenia z serwerem. Oferta czeka i zostanie wysłana automatycznie.',
  'result.duplicate': 'Ta oferta jest już zapisana.',
  'result.invalid': 'Serwer odrzucił niektóre pola. Sprawdź je i spróbuj ponownie.',
  'result.signedOut': 'Sesja wygasła. Zaloguj się i zapisz ponownie.',
  'result.error': 'Nie udało się zapisać (kod: {code}).',
  'signIn.title': 'Logowanie',
  'signIn.intro': 'Zaloguj się, aby zapisywać oferty na swoim koncie JustMakeAwsomeCv.',
  'signIn.devHint':
    'Logowanie deweloperskie: lokalne API wydaje token dla dowolnego adresu e-mail. Używaj tylko z lokalnym API.',
  'signIn.email': 'E-mail',
  'signIn.name': 'Imię (opcjonalnie)',
  'signIn.submit': 'Zaloguj się',
  'signIn.busy': 'Logowanie…',
  'signIn.failed': 'Logowanie nie powiodło się (kod: {code}).',
  'account.signedInAs': 'Zalogowano jako {name}',
  'account.signOut': 'Wyloguj',
  'popup.queue': 'Oferty czekające na wysłanie: {count}',
  'popup.retry': 'Wyślij teraz',
  'popup.failed': 'Nie zapisano: {title}, {company} ({error})',
  'popup.discard': 'Odrzuć',
  'popup.recent': 'Ostatnio zapisane',
  'popup.noRecent': 'Nic jeszcze nie zapisano z tej przeglądarki.',
  'popup.openApp': 'Otwórz JustMakeAwsomeCv',
  'popup.shortcut': 'Na stronie oferty: Alt+Shift+S lub menu pod prawym przyciskiem myszy.',
  'popup.settings': 'Ustawienia',
  'options.title': 'Ustawienia JustMakeAwsomeCv',
  'options.language': 'Język',
  'options.defaultStage': 'Etap zapisywanych ofert',
  'options.cvLanguage': 'Język CV zapisywanych ofert',
  'options.saved': 'Zapisano ustawienia.',
  'options.privacy':
    'Rozszerzenie odczytuje ofertę tylko wtedy, gdy poprosisz o jej zapisanie, i tylko na obsługiwanych portalach. Na LinkedIn czyta wyłącznie otwartą ofertę i niczego nie wysyła do LinkedIn.',
};

const dictionaries: Record<Language, Record<MessageKey, string>> = { en, pl };

export type Translate = (key: MessageKey, vars?: Record<string, string | number>) => string;

/** Translator for a language; `{name}` placeholders are replaced with `vars` (as plain text). */
export function translator(language: Language): Translate {
  const dictionary = dictionaries[language];
  return (key, vars) =>
    dictionary[key].replace(/\{(\w+)\}/g, (match, name: string) =>
      vars && name in vars ? String(vars[name]) : match,
    );
}

export const stageKey = (stage: StageId): MessageKey => `stage.${stage}`;

export function formatDate(language: Language, iso: string): string {
  const date = new Date(iso);
  return Number.isNaN(date.getTime())
    ? ''
    : new Intl.DateTimeFormat(language === 'pl' ? 'pl-PL' : 'en-GB', {
        day: '2-digit',
        month: '2-digit',
        year: 'numeric',
      }).format(date);
}

export const browserLanguage = (): Language =>
  globalThis.navigator.language.toLowerCase().startsWith('pl') ? 'pl' : 'en';
