import { browser } from 'wxt/browser';
import { z } from 'zod';
import { config } from '../shared/config';
import type { NewVersion } from '../shared/messages';
import { resolveApiUrl } from '../shared/settings';
import { read, remove, write } from '../shared/store';
import { isNewer } from '../shared/version';
import { withSession } from './api';
import { getToken } from './auth';
import { isWorking } from './busy';

export const VERSION_ALARM = 'new-version';
const PERIOD_MINUTES = 15;
/** The version this extension last reloaded itself for: one try each, whatever came of it. */
const TRIED = 'version.tried';
/** A new version that asks for more access and waits for the user. */
const WAITING = 'version.waiting';

const installedSchema = z.object({ version: z.string().nullable() });

const list = z.array(z.string()).default([]);
const manifestSchema = z.object({
  version: z.string(),
  permissions: list,
  host_permissions: list,
  content_scripts: z.array(z.object({ matches: list })).default([]),
});
type Manifest = z.output<typeof manifestSchema>;

export type VersionCheck =
  'current' | 'unknown' | 'tried' | 'damaged' | 'busy' | 'needsUser' | 'reloading';

/** Keeps the check going while the browser is open (an alarm survives the service worker). */
export async function scheduleVersionChecks(): Promise<void> {
  if (config.auth === 'local' && !(await browser.alarms.get(VERSION_ALARM))) {
    await browser.alarms.create(VERSION_ALARM, {
      delayInMinutes: 1,
      periodInMinutes: PERIOD_MINUTES,
    });
  }
}

/**
 * After an app update the files of this extension are already the new ones, but an open browser runs the
 * old extension until it is reloaded. Reloads it once for a version, when nothing is being saved and no
 * panel, popup or settings page is open. Settings, the pairing and waiting offers are kept in local storage.
 */
export async function checkForNewVersion(): Promise<VersionCheck> {
  if (config.auth !== 'local') {
    return 'unknown';
  }

  const running = browser.runtime.getManifest().version;
  const installed = await installedVersion();
  if (installed === null) {
    return 'unknown';
  }

  if (!isNewer(installed, running)) {
    await remove('local', WAITING);
    return 'current';
  }

  if ((await read<string>('local', TRIED)) === installed) {
    return 'tried';
  }

  const manifest = await manifestOnDisk();
  if (manifest?.version !== installed) {
    // Still being copied, damaged, or this browser loaded the extension from another folder.
    return 'damaged';
  }

  const access = addedAccess(manifest);
  if (access.length > 0) {
    await write('local', WAITING, { version: installed, access } satisfies NewVersion);
    return 'needsUser';
  }

  if (isWorking() || (await hasOpenPages())) {
    await browser.alarms.create(VERSION_ALARM, {
      delayInMinutes: 1,
      periodInMinutes: PERIOD_MINUTES,
    });
    return 'busy';
  }

  await reloadInto(installed);
  return 'reloading';
}

/** The new version that waits for the user, shown in the popup. */
export async function waitingVersion(): Promise<NewVersion | null> {
  const waiting = await read<NewVersion>('local', WAITING);
  return waiting && isNewer(waiting.version, browser.runtime.getManifest().version)
    ? waiting
    : null;
}

/** The user agreed to the new version (the popup closes with the reload). */
export async function acceptNewVersion(): Promise<null> {
  const waiting = await waitingVersion();
  if (waiting && (await manifestOnDisk())?.version === waiting.version) {
    await reloadInto(waiting.version);
  }

  return null;
}

async function reloadInto(version: string) {
  await write('local', TRIED, version);
  await remove('local', WAITING);
  browser.runtime.reload();
}

async function installedVersion(): Promise<string | null> {
  try {
    const result = await withSession(async () => ({
      response: await fetch(`${await resolveApiUrl()}/api/v1/local/extension`, {
        headers: { Authorization: `Bearer ${(await getToken()) ?? ''}` },
      }),
    }));
    if (result === 'signedOut' || !result.response.ok) {
      return null;
    }

    return installedSchema.parse(await result.response.json()).version;
  } catch {
    // The desktop app is closed, or older than this question.
    return null;
  }
}

/** The manifest as it is in the folder now: the browser reads an unpacked extension's files from the disk. */
async function manifestOnDisk(): Promise<Manifest | null> {
  try {
    const response = await fetch(`${browser.runtime.getURL('/')}manifest.json`, {
      cache: 'no-store',
    });
    return manifestSchema.parse(await response.json());
  } catch {
    return null;
  }
}

const accessOf = (manifest: Manifest) => [
  ...manifest.permissions,
  ...manifest.host_permissions,
  ...manifest.content_scripts.flatMap((script) => script.matches),
];

/** Permissions and sites the new version has and this one does not. */
function addedAccess(next: Manifest): string[] {
  const now = new Set(accessOf(manifestSchema.parse(browser.runtime.getManifest())));
  return [...new Set(accessOf(next))].filter((item) => !now.has(item));
}

/** A popup, side panel or settings page is open: the user may be typing there. */
async function hasOpenPages(): Promise<boolean> {
  const contexts = await browser.runtime.getContexts({});
  return contexts.some((context) => context.contextType !== 'BACKGROUND');
}
