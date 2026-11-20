import { setupServer } from 'msw/node';

/** The API (and the sign-in authority) as seen by the service worker in tests. */
export const server = setupServer();
