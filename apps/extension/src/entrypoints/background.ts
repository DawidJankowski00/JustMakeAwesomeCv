import { browser } from 'wxt/browser';
import { defineBackground } from 'wxt/utils/define-background';
import { track } from '../background/busy';
import { forgetDraft, handleMessage, saveFromTab } from '../background/handler';
import { checkForNewVersion, scheduleVersionChecks, VERSION_ALARM } from '../background/newVersion';
import { FLUSH_ALARM, flushQueue, restoreQueue } from '../background/save';
import { translator } from '../shared/i18n';
import { portalMatches } from '../shared/portals';
import type { Envelope } from '../shared/send';
import { getSettings, watchSettings } from '../shared/settings';

const MENU_ID = 'save-offer';

async function createMenu() {
  const t = translator((await getSettings()).language);
  await browser.contextMenus.removeAll();
  browser.contextMenus.create({
    id: MENU_ID,
    title: t('menu.save'),
    contexts: ['page'],
    documentUrlPatterns: portalMatches,
  });
}

export default defineBackground(() => {
  browser.runtime.onMessage.addListener((message, sender, sendResponse) => {
    const result = handleMessage(message, sender);
    if (!result) {
      return false;
    }

    track(result).then(
      (value) => {
        sendResponse({ ok: true, value } satisfies Envelope);
      },
      (error: unknown) => {
        sendResponse({ ok: false, error: String(error) } satisfies Envelope);
      },
    );
    return true;
  });

  browser.runtime.onInstalled.addListener(() => {
    void createMenu();
  });
  watchSettings(() => {
    void createMenu();
  });

  browser.contextMenus.onClicked.addListener((info, tab) => {
    if (info.menuItemId === MENU_ID) {
      void track(saveFromTab(tab));
    }
  });
  browser.commands.onCommand.addListener((command, tab) => {
    if (command === 'save-offer') {
      void track(saveFromTab(tab));
    }
  });

  browser.tabs.onRemoved.addListener((tabId) => {
    void forgetDraft(tabId);
  });

  browser.alarms.onAlarm.addListener((alarm) => {
    if (alarm.name === FLUSH_ALARM) {
      void flushQueue();
    } else if (alarm.name === VERSION_ALARM) {
      void checkForNewVersion();
    }
  });
  self.addEventListener('online', () => {
    void flushQueue();
  });
  void restoreQueue().then(flushQueue);
  void scheduleVersionChecks();
});
