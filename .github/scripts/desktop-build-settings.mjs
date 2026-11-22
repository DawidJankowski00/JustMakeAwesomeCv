// Writes the desktop app's build settings (src/desktop/Jmac.Desktop/appsettings.json) from the repository
// variables: the production API and web app, the Microsoft sign-in and the update address. Values not set keep the
// committed (development) ones, but a release (DESKTOP_RELEASE=true) must have the API address and the Microsoft
// sign-in. Nothing secret goes into the app: these values are public.
import { readFileSync, writeFileSync } from 'node:fs';

const [file] = process.argv.slice(2);
const env = (name) => (process.env[name] ?? '').trim();
const release = env('DESKTOP_RELEASE') === 'true';

function httpsUrl(name) {
  const value = env(name);
  if (!value) {
    return undefined;
  }
  const url = new URL(value);
  // The app refuses the rest too: a query, a fragment or credentials have no place in a base address.
  if (url.protocol !== 'https:' || url.search || url.hash || url.username || url.password) {
    throw new Error(`${name} must be an https address without a query, fragment or credentials.`);
  }
  return url.href;
}

const settings = JSON.parse(readFileSync(file, 'utf8'));

const api = httpsUrl('DESKTOP_API_URL');
if (api) {
  settings.apiBaseUrl = api;
} else if (release) {
  throw new Error('The DESKTOP_API_URL repository variable is required for a release.');
}

// A release without its own web address uses the API's (never the development one).
settings.webBaseUrl = httpsUrl('DESKTOP_WEB_URL') ?? (release ? undefined : settings.webBaseUrl);

// A release build has no development sign-in: without Microsoft sign-in nobody could sign in.
if (
  release &&
  !(env('AUTH_DESKTOP_CLIENT_ID') && env('AUTH_AUTHORITY') && env('AUTH_WEB_SCOPES'))
) {
  throw new Error(
    'AUTH_DESKTOP_CLIENT_ID, AUTH_AUTHORITY and AUTH_WEB_SCOPES are required for a release.',
  );
}
if (env('AUTH_DESKTOP_CLIENT_ID')) {
  settings.microsoftSignIn = {
    clientId: env('AUTH_DESKTOP_CLIENT_ID'),
    authority: env('AUTH_AUTHORITY'),
    scopes: env('AUTH_WEB_SCOPES').split(/\s+/).filter(Boolean),
  };
}

// Updates come from a public repository's releases (the app has no token); without one, the build has no updates.
const releasesRepository = env('DESKTOP_RELEASES_REPO');
if (releasesRepository) {
  const [owner, name, ...rest] = releasesRepository.split('/');
  const valid = (part) => /^[\w.-]+$/.test(part ?? '') && part !== '.' && part !== '..';
  if (rest.length > 0 || !valid(owner) || !valid(name)) {
    throw new Error('DESKTOP_RELEASES_REPO must be owner/name.');
  }
  settings.updateUrl = `https://github.com/${releasesRepository}`;
}

writeFileSync(file, `${JSON.stringify(settings, null, 2)}\n`);
console.log(
  `API ${settings.apiBaseUrl}; updates ${settings.updateUrl ?? 'off'}; Microsoft sign-in ${settings.microsoftSignIn?.clientId ? 'on' : 'off'}`,
);
