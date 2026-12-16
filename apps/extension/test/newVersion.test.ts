// @vitest-environment node
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { browser } from 'wxt/browser';
import { fakeBrowser } from 'wxt/testing/fake-browser';
import { manifestVersion } from '../build-config';
import { track } from '../src/background/busy';
import { handleMessage } from '../src/background/handler';
import {
  acceptNewVersion,
  checkForNewVersion,
  scheduleVersionChecks,
  VERSION_ALARM,
  waitingVersion,
} from '../src/background/newVersion';
import { config } from '../src/shared/config';
import { read, write } from '../src/shared/store';
import { isNewer } from '../src/shared/version';

const RUNNING = {
  manifest_version: 3,
  name: 'JustMakeAwsomeCv',
  version: '0.4.4',
  permissions: ['storage', 'sidePanel', 'contextMenus', 'alarms'],
  host_permissions: ['http://127.0.0.1/*'],
  content_scripts: [{ matches: ['https://justjoin.it/*'], js: ['content.js'] }],
};

describe('a new version of the extension installed by the desktop app', () => {
  const originalAuth = config.auth;
  const reload = vi.fn();
  let installed: unknown;
  let onDisk: string;
  let contexts: { contextType: string }[];
  let apiStatus: number;
  let authorization: string | null;

  beforeEach(async () => {
    config.auth = 'local';
    installed = { version: '0.4.5' };
    onDisk = JSON.stringify({ ...RUNNING, version: '0.4.5' });
    contexts = [{ contextType: 'BACKGROUND' }];
    apiStatus = 200;
    authorization = null;
    reload.mockReset();
    vi.spyOn(browser.runtime, 'getManifest').mockReturnValue(RUNNING as never);
    fakeBrowser.runtime.reload = reload;
    fakeBrowser.runtime.getContexts = (() => Promise.resolve(contexts)) as never;
    vi.stubGlobal('fetch', (input: string, init?: RequestInit) => {
      if (input.endsWith('/manifest.json')) {
        return Promise.resolve(new Response(onDisk));
      }

      expect(input).toBe('http://127.0.0.1:47820/api/v1/local/extension');
      authorization = new Headers(init?.headers).get('Authorization');
      return Promise.resolve(Response.json(installed, { status: apiStatus }));
    });
    await write('local', 'auth.localSession', {
      accessToken: 'paired',
      expiresAt: Date.now() + 86_400_000,
    });
  });

  afterEach(() => {
    config.auth = originalAuth;
  });

  it('reloads the extension once for a version and keeps the pairing and the waiting offers', async () => {
    await write('local', 'queue', [{ key: 'waiting' }]);

    expect(await checkForNewVersion()).toBe('reloading');
    expect(reload).toHaveBeenCalledOnce();
    expect(authorization).toBe('Bearer paired');

    // The reload brought the same old version back (a folder the browser could not read): no second try.
    expect(await checkForNewVersion()).toBe('tried');
    expect(reload).toHaveBeenCalledOnce();
    expect(await read('local', 'auth.localSession')).toBeDefined();
    expect(await read('local', 'queue')).toEqual([{ key: 'waiting' }]);

    // The next version gets its own try.
    installed = { version: '0.5.0' };
    onDisk = JSON.stringify({ ...RUNNING, version: '0.5.0' });
    expect(await checkForNewVersion()).toBe('reloading');
    expect(reload).toHaveBeenCalledTimes(2);
  });

  it.each([
    ['the same', { version: '0.4.4' }, 'current'],
    ['an older', { version: '0.4.3' }, 'current'],
    ['no', { version: null }, 'unknown'],
    ['a strange', { version: 45 }, 'unknown'],
  ])('does nothing for %s version', async (_name, answer, expected) => {
    installed = answer;
    expect(await checkForNewVersion()).toBe(expected);
    expect(reload).not.toHaveBeenCalled();
  });

  it('does nothing when the app is older, closed or no longer paired', async () => {
    apiStatus = 404;
    expect(await checkForNewVersion()).toBe('unknown');
    apiStatus = 401;
    expect(await checkForNewVersion()).toBe('unknown');
    expect(await checkForNewVersion()).toBe('unknown');
    expect(reload).not.toHaveBeenCalled();
  });

  it.each([
    ['still the old files', JSON.stringify(RUNNING)],
    ['a damaged manifest', '{"version":"0.4.5"'],
  ])('waits when the folder has %s, and tries later', async (_name, manifest) => {
    onDisk = manifest;
    expect(await checkForNewVersion()).toBe('damaged');
    expect(reload).not.toHaveBeenCalled();

    onDisk = JSON.stringify({ ...RUNNING, version: '0.4.5' });
    expect(await checkForNewVersion()).toBe('reloading');
  });

  it('waits while an offer is being saved or a page of the extension is open', async () => {
    let finish: () => void = () => undefined;
    const saving = track(
      new Promise<void>((resolve) => {
        finish = resolve;
      }),
    );
    expect(await checkForNewVersion()).toBe('busy');
    finish();
    await saving;

    contexts = [{ contextType: 'BACKGROUND' }, { contextType: 'SIDE_PANEL' }];
    expect(await checkForNewVersion()).toBe('busy');
    expect(reload).not.toHaveBeenCalled();
    // Asked again soon, not a quarter of an hour later.
    const alarm = await browser.alarms.get(VERSION_ALARM);
    expect(alarm?.scheduledTime).toBeLessThanOrEqual(Date.now() + 60_000);

    contexts = [{ contextType: 'BACKGROUND' }];
    expect(await checkForNewVersion()).toBe('reloading');
  });

  it('asks the user before a version that needs more access', async () => {
    onDisk = JSON.stringify({
      ...RUNNING,
      version: '0.4.5',
      permissions: [...RUNNING.permissions, 'downloads'],
      content_scripts: [{ matches: ['https://justjoin.it/*', 'https://example.com/*'] }],
    });
    expect(await checkForNewVersion()).toBe('needsUser');
    expect(reload).not.toHaveBeenCalled();
    expect(await waitingVersion()).toEqual({
      version: '0.4.5',
      access: ['downloads', 'https://example.com/*'],
    });

    await acceptNewVersion();
    expect(reload).toHaveBeenCalledOnce();
    expect(await waitingVersion()).toBeNull();
  });

  it('accepts the consent only from the pages of the extension', async () => {
    const page = { id: browser.runtime.id, url: 'https://justjoin.it/x', tab: { id: 1 } } as never;
    await expect(handleMessage({ type: 'acceptNewVersion' }, page)).rejects.toThrow('Not allowed.');
  });

  it('checks every quarter of an hour, in the local edition only', async () => {
    await scheduleVersionChecks();
    expect((await browser.alarms.get(VERSION_ALARM))?.periodInMinutes).toBe(15);

    await browser.alarms.clear(VERSION_ALARM);
    config.auth = 'development';
    await scheduleVersionChecks();
    expect(await browser.alarms.get(VERSION_ALARM)).toBeUndefined();
    expect(await checkForNewVersion()).toBe('unknown');
  });
});

describe('versions', () => {
  it.each([
    ['0.4.10', '0.4.9', true],
    ['1.0', '0.9.9', true],
    ['0.4.5.1', '0.4.5', true],
    ['0.4.5', '0.4.5.0', false],
    ['0.4.4', '0.4.5', false],
    ['next', '0.4.5', false],
  ])('%s is newer than %s: %s', (candidate, current, expected) => {
    expect(isNewer(candidate, current)).toBe(expected);
  });

  it.each([
    ['0.4.5', '0.4.5'],
    ['0.4.5-beta.1', '0.4.5'],
    ['', undefined],
    ['latest', undefined],
  ])('a release %j gives the manifest version %s', (release, expected) => {
    expect(manifestVersion({ JMAC_VERSION: release })).toBe(expected);
  });
});
