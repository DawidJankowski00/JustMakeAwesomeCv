import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';

/** MSW server of the tests: default empty handlers for background inbox/settings queries; tests override with `server.use()`. */
export const server = setupServer(
  http.get('*/api/v1/profile/proposals', () =>
    HttpResponse.json({
      pending: [],
      autoSaved: [],
      recentResolved: [],
      settings: { autoSaveNew: false, gitHubAccount: null },
    }),
  ),
  http.get('*/api/v1/profile/proposals/settings', () =>
    HttpResponse.json({ autoSaveNew: false, gitHubAccount: null }),
  ),
);
